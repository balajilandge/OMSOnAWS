using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Oms.Core.Auth;
using Oms.Core.Cash;
using Oms.Core.Data;
using Oms.Core.Kyc;
using Oms.Core.Orders;
using Oms.Core.Tenancy;

// The database package. For each microservice database (OmsAuth, OmsKyc, OmsCash, OmsOrders on the same SQL Server):
//   1. apply pending EF Core migrations (creates the database on first run),
//   2. ensure the service's own SQL login (oms_auth, ...) with read/write on its database only (when a password is configured),
// then seed reference data per tenant (back-office admin, fund list).
// Exit code 0 = all databases up to date; non-zero = failed (the deploy pipeline stops and does not switch the apps).
if (EF.IsDesignTime) return 0; // `dotnet ef` loads this assembly; it uses the design-time factories below instead.

var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { Args = args, ContentRootPath = AppContext.BaseDirectory });
var config = builder.Configuration;

await Deploy.MigrateAsync<AuthDbContext>(config, "Auth", o => new AuthDbContext(o));
await Deploy.MigrateAsync<KycDbContext>(config, "Kyc", o => new KycDbContext(o));
await Deploy.MigrateAsync<CashDbContext>(config, "Cash", o => new CashDbContext(o));
await Deploy.MigrateAsync<OrdersDbContext>(config, "Orders", o => new OrdersDbContext(o));

foreach (var tenant in Tenants.All)
{
    var context = new TenantContext();
    context.Set(tenant.Code);
    await using var auth = new AuthDbContext(Deploy.Options<AuthDbContext>(config, "Auth"), context);
    await using var orders = new OrdersDbContext(Deploy.Options<OrdersDbContext>(config, "Orders"), context);
    var added = new[]
    {
        await AuthReferenceData.SeedAdminAsync(auth, tenant.Code, config[$"Seed:{tenant.Code}:AdminEmail"], config[$"Seed:{tenant.Code}:AdminPassword"],
            config[$"Seed:{tenant.Code}:AdminPhone"]),
        await OrdersReferenceData.SeedFundsAsync(orders, tenant.Code),
    }.Where(x => x is not null).ToList();
    Console.WriteLine($"Reference data {tenant.Code} ({tenant.Name}): {(added.Count == 0 ? "already present" : "added " + string.Join("; ", added))}");
}
return 0;

static class Deploy
{
    public static string Database(string service) => "Oms" + service;
    public static string Login(string service) => "oms_" + service.ToLowerInvariant();

    /// <summary>Admin connection (ConnectionStrings:Master + Database:Passwords:Master) pointed at the service's database.</summary>
    public static string AdminConnection(IConfiguration config, string service)
    {
        var cs = new SqlConnectionStringBuilder(OmsDatabase.ConnectionString(config, "Master")) { InitialCatalog = Database(service) };
        return cs.ConnectionString;
    }

    public static DbContextOptions<T> Options<T>(IConfiguration config, string service) where T : DbContext =>
        new DbContextOptionsBuilder<T>().UseSqlServer(AdminConnection(config, service), sql => sql.CommandTimeout(600)).Options;

    public static async Task MigrateAsync<T>(IConfiguration config, string service, Func<DbContextOptions<T>, T> create) where T : DbContext
    {
        await using (var db = create(Options<T>(config, service)))
        {
            var pending = (await db.Database.GetPendingMigrationsAsync()).ToList();
            Console.WriteLine($"{Database(service)}: " + (pending.Count == 0 ? "no pending migrations" : $"applying {string.Join(", ", pending)}"));
            await db.Database.MigrateAsync();
        }
        await EnsureServiceLoginAsync(config, service);
    }

    /// <summary>The service's own login: db_datareader + db_datawriter on its database, nothing else. Password from Database:Passwords:{service}.</summary>
    private static async Task EnsureServiceLoginAsync(IConfiguration config, string service)
    {
        var password = config[$"Database:Passwords:{service}"];
        if (string.IsNullOrEmpty(password)) return;   // local development uses Windows authentication
        var login = Login(service);

        var master = new SqlConnectionStringBuilder(OmsDatabase.ConnectionString(config, "Master")) { InitialCatalog = "master" };
        await Execute(master.ConnectionString, """
            DECLARE @sql nvarchar(max) = CASE WHEN EXISTS (SELECT 1 FROM sys.server_principals WHERE name = @login)
                THEN N'ALTER LOGIN ' + QUOTENAME(@login) + N' WITH PASSWORD = ' + QUOTENAME(@password, '''')
                ELSE N'CREATE LOGIN ' + QUOTENAME(@login) + N' WITH PASSWORD = ' + QUOTENAME(@password, '''') + N', CHECK_POLICY = OFF' END;
            EXEC (@sql);
            """, login, password);

        // EXEC (...) only accepts variables and literals, so each dynamic statement is built in @sql first.
        await Execute(AdminConnection(config, service), """
            DECLARE @user sysname = QUOTENAME(@login), @sql nvarchar(max);
            IF NOT EXISTS (SELECT 1 FROM sys.database_principals WHERE name = @login)
            BEGIN
                SET @sql = N'CREATE USER ' + @user + N' FOR LOGIN ' + @user;
                EXEC (@sql);
            END
            SET @sql = N'ALTER ROLE db_datareader ADD MEMBER ' + @user;
            EXEC (@sql);
            SET @sql = N'ALTER ROLE db_datawriter ADD MEMBER ' + @user;
            EXEC (@sql);
            """, login, password);
        Console.WriteLine($"{Database(service)}: login {login} has read/write access");
    }

    private static async Task Execute(string connectionString, string sql, string login, string password)
    {
        await using var conn = new SqlConnection(connectionString);
        await conn.OpenAsync();
        await using var cmd = new SqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("@login", login);
        cmd.Parameters.AddWithValue("@password", password);
        await cmd.ExecuteNonQueryAsync();
    }
}

/// <summary>Used by `dotnet ef` (migrations add / script) at design time, one per service DbContext.</summary>
public abstract class DesignTimeFactory<T>(string service, Func<DbContextOptions<T>, T> create) : IDesignTimeDbContextFactory<T> where T : DbContext
{
    public T CreateDbContext(string[] args)
    {
        var config = new ConfigurationBuilder()
            .SetBasePath(AppContext.BaseDirectory)
            .AddJsonFile("appsettings.json", optional: true)
            .AddJsonFile("appsettings.Development.json", optional: true)
            .AddEnvironmentVariables()
            .Build();
        return create(Deploy.Options<T>(config, service));
    }
}

public class AuthDesignTimeFactory() : DesignTimeFactory<AuthDbContext>("Auth", o => new AuthDbContext(o));
public class KycDesignTimeFactory() : DesignTimeFactory<KycDbContext>("Kyc", o => new KycDbContext(o));
public class CashDesignTimeFactory() : DesignTimeFactory<CashDbContext>("Cash", o => new CashDbContext(o));
public class OrdersDesignTimeFactory() : DesignTimeFactory<OrdersDbContext>("Orders", o => new OrdersDbContext(o));
