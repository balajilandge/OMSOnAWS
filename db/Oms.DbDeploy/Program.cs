using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.SqlServer.Dac;
using Oms.Core.Auth;
using Oms.Core.Cash;
using Oms.Core.Data;
using Oms.Core.Kyc;
using Oms.Core.Orders;
using Oms.Core.Tenancy;

// The database package. The schema of each microservice database (OmsAuth, OmsKyc, OmsCash, OmsOrders on the same SQL Server)
// lives in a SQL database project (db/sql/<Database>), built into a DACPAC. For each database this task:
//   1. creates the (empty) database if it does not exist,
//   2. publishes the DACPAC: the changes needed to match the project are worked out against the live database, logged
//      as a script, and applied. A change that could lose data (dropping a column, narrowing a type...) is refused;
//      objects that are not in the project are left alone,
//   3. ensures the service's own SQL login (oms_auth, ...) with read/write on its database only (when a password is configured),
//   4. checks that the EF Core model the services use matches the schema (every mapped table and column exists, and no
//      required column is unknown to the model), so a schema/model mismatch stops the release before the apps switch.
// Then it seeds reference data per tenant (back-office admin, fund list).
// Exit code 0 = all databases up to date; non-zero = failed (the deploy pipeline stops and does not switch the apps).
// "verify" as the first argument runs only steps 4 (no changes are made).
var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { Args = args, ContentRootPath = AppContext.BaseDirectory });
var config = builder.Configuration;
var verifyOnly = args.Contains("verify", StringComparer.OrdinalIgnoreCase);
Deploy.NameSuffix = config["Database:NameSuffix"] ?? "";   // test runs only: deploy to scratch databases (OmsAuth_t1, ...)

try
{
    // Creating databases side by side on a brand-new server deadlocks and can exceed the default 30 s command timeout,
    // so the (cheap) CREATE DATABASE steps run one after the other first.
    if (!verifyOnly)
        foreach (var service in Deploy.Services) await Deploy.EnsureDatabaseAsync(config, service);

    // The four databases are independent, so they are deployed at the same time (each publish is CPU-heavy in DacFx).
    await Task.WhenAll(Deploy.Services.Select(service => Task.Run(async () =>
    {
        if (!verifyOnly)
        {
            // Creating the databases side by side on a brand-new server can make SQL Server pick one of the sessions as a
            // deadlock victim ("Rerun the transaction"). Every step is safe to repeat, so just run the database again.
            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    Deploy.Publish(config, service);
                    await Deploy.EnsureServiceLoginAsync(config, service);
                    break;
                }
                catch (Exception ex) when (attempt < 4 && ex.ToString().Contains("deadlock", StringComparison.OrdinalIgnoreCase))
                {
                    Console.WriteLine($"{service}: deadlock on attempt {attempt}, trying again");
                    await Task.Delay(TimeSpan.FromSeconds(5 * attempt));
                }
            }
        }
        await Verify.ModelMatchesSchemaAsync(config, service);
    })));
}
catch (Exception ex)
{
    Console.Error.WriteLine($"DATABASE DEPLOYMENT FAILED: {ex.Message}");
    Exit(1);
    return 1;
}
if (verifyOnly) { Exit(0); return 0; }

foreach (var tenant in Tenants.All)
{
    var context = new TenantContext();
    context.Set(tenant.Code);
    await using var auth = new AuthDbContext(Deploy.Options<AuthDbContext>(config, "Auth"), context);
    await using var orders = new OrdersDbContext(Deploy.Options<OrdersDbContext>(config, "Orders"), context);
    var added = new[]
    {
        // Password from Secrets Manager (Seed:<CODE>:AdminPassword); email and phone from the secret / config if set, else from tenants.json.
        await AuthReferenceData.SeedAdminAsync(auth, tenant.Code, config[$"Seed:{tenant.Code}:AdminEmail"] ?? tenant.AdminEmail, config[$"Seed:{tenant.Code}:AdminPassword"] ?? config["Seed:DefaultAdminPassword"],
            config[$"Seed:{tenant.Code}:AdminPhone"] ?? tenant.AdminPhone),
        await OrdersReferenceData.SeedFundsAsync(orders, tenant.Code),
    }.Where(x => x is not null).ToList();
    Console.WriteLine($"Reference data {tenant.Code} ({tenant.Name}): {(added.Count == 0 ? "already present" : "added " + string.Join("; ", added))}");
}
Exit(0);
return 0;

// DacFx leaves a non-background thread running in the container, which keeps the process (and the ECS task) alive for
// about 25 minutes after the work is done. Exit explicitly, once the output is flushed.
static void Exit(int code)
{
    Console.Out.Flush();
    Console.Error.Flush();
    Environment.Exit(code);
}

static class Deploy
{
    public static readonly string[] Services = ["Auth", "Kyc", "Cash", "Orders"];

    public static string NameSuffix { get; set; } = "";
    public static string Database(string service) => "Oms" + service + NameSuffix;
    public static string Login(string service) => "oms_" + service.ToLowerInvariant();

    private static string MasterConnection(IConfiguration config) =>
        new SqlConnectionStringBuilder(OmsDatabase.ConnectionString(config, "Master")) { InitialCatalog = "master" }.ConnectionString;

    /// <summary>Admin connection (ConnectionStrings:Master + Database:Passwords:Master) pointed at the service's database.</summary>
    public static string AdminConnection(IConfiguration config, string service) =>
        new SqlConnectionStringBuilder(OmsDatabase.ConnectionString(config, "Master")) { InitialCatalog = Database(service) }.ConnectionString;

    public static DbContextOptions<T> Options<T>(IConfiguration config, string service) where T : DbContext =>
        new DbContextOptionsBuilder<T>().UseSqlServer(AdminConnection(config, service), sql => sql.CommandTimeout(600)).Options;

    /// <summary>An empty database with the server's defaults (on RDS the files are managed by AWS); the DACPAC then fills it.</summary>
    public static async Task EnsureDatabaseAsync(IConfiguration config, string service)
    {
        await using var conn = new SqlConnection(MasterConnection(config));
        await conn.OpenAsync();
        await using var cmd = new SqlCommand("""
            DECLARE @missing int = CASE WHEN DB_ID(@db) IS NULL THEN 1 ELSE 0 END;
            IF @missing = 1
            BEGIN
                DECLARE @sql nvarchar(max) = N'CREATE DATABASE ' + QUOTENAME(@db);
                EXEC (@sql);
            END
            SELECT @missing;
            """, conn) { CommandTimeout = 600 };
        cmd.Parameters.AddWithValue("@db", Database(service));
        var created = (int)(await cmd.ExecuteScalarAsync())! == 1;
        if (created) Console.WriteLine($"{Database(service)}: database created");
    }

    /// <summary>Location of the service's DACPAC: next to the program in the container, else the SQL project's build output.</summary>
    private static string DacpacPath(IConfiguration config, string service)
    {
        var file = "Oms" + service + ".dacpac";
        var candidates = new List<string>();
        if (config["Dacpac:Directory"] is { Length: > 0 } dir) candidates.Add(Path.Combine(dir, file));
        candidates.Add(Path.Combine(AppContext.BaseDirectory, "dacpacs", file));
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            foreach (var cfg in new[] { "Release", "Debug" })
                candidates.Add(Path.Combine(d.FullName, "db", "sql", "Oms" + service, "bin", cfg, file));
        return candidates.FirstOrDefault(File.Exists) ?? throw new FileNotFoundException($"{file} not found (looked in {string.Join("; ", candidates.Take(2))}...)");
    }

    public static void Publish(IConfiguration config, string service)
    {
        var db = Database(service);
        var path = DacpacPath(config, service);
        Console.WriteLine($"{db}: publishing {Path.GetFileName(path)}");
        var services = new DacServices(MasterConnection(config));
        services.Message += (_, e) =>
        {
            if (e.Message.MessageType is DacMessageType.Error or DacMessageType.Warning) Console.WriteLine($"  {e.Message.MessageType}: {e.Message.Message}");
        };
        using var package = DacPackage.Load(path);
        var options = new DacDeployOptions
        {
            BlockOnPossibleDataLoss = true,        // refuse changes that could lose data (drop column, narrower type, ...)
            DropObjectsNotInSource = false,        // never drop what the project does not know (e.g. the old __EFMigrationsHistory)
            IgnoreFileAndLogFilePath = true,       // RDS manages the files
            IgnoreFilegroupPlacement = true,
            ScriptDatabaseOptions = false,         // keep the server's database settings
            ScriptDatabaseCollation = false,
            ScriptDatabaseCompatibility = false,
            AllowIncompatiblePlatform = true,
            CommandTimeout = 600,
            // Logins, users and their permissions are managed by this task (EnsureServiceLoginAsync), not by the schema project.
            ExcludeObjectTypes = [ObjectType.Users, ObjectType.Logins, ObjectType.RoleMembership, ObjectType.Permissions],
        };

        var script = services.GenerateDeployScript(package, db, options);
        var lines = script.Split('\n').Select(l => l.TrimEnd()).Where(l => l.Length > 0).ToList();
        var changes = lines.Count(l => l.StartsWith("ALTER ", StringComparison.OrdinalIgnoreCase) || l.StartsWith("CREATE ", StringComparison.OrdinalIgnoreCase)
            || l.StartsWith("DROP ", StringComparison.OrdinalIgnoreCase) || l.StartsWith("EXECUTE sp_", StringComparison.OrdinalIgnoreCase)
            || l.StartsWith("INSERT ", StringComparison.OrdinalIgnoreCase) || l.StartsWith("UPDATE ", StringComparison.OrdinalIgnoreCase));
        Console.WriteLine($"{db}: {(changes == 0 ? "schema already matches the project, no changes" : $"{changes} change statement(s) to apply")}");
        if (changes > 0)
        {
            Console.WriteLine("---- deploy script ----");
            Console.WriteLine(script);
            Console.WriteLine("---- end of deploy script ----");
            services.Deploy(package, db, upgradeExisting: true, options: options);
            Console.WriteLine($"{db}: changes applied");
        }
    }

    /// <summary>The service's own login: db_datareader + db_datawriter on its database, nothing else. Password from Database:Passwords:{service}.</summary>
    public static async Task EnsureServiceLoginAsync(IConfiguration config, string service)
    {
        var password = config[$"Database:Passwords:{service}"];
        if (string.IsNullOrEmpty(password)) return;   // local development uses Windows authentication
        var login = Login(service);

        await Execute(MasterConnection(config), """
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

/// <summary>
/// The SQL project owns the schema and EF Core is used for data access, so the two have to agree. This compares the EF model
/// of the service with the live database: every mapped table and column must exist, and a column the model does not know
/// must not be required (NOT NULL without a default), because the service's inserts would then fail.
/// </summary>
static class Verify
{
    public static async Task ModelMatchesSchemaAsync(IConfiguration config, string service)
    {
        await using DbContext db = service switch
        {
            "Auth" => new AuthDbContext(Deploy.Options<AuthDbContext>(config, service)),
            "Kyc" => new KycDbContext(Deploy.Options<KycDbContext>(config, service)),
            "Cash" => new CashDbContext(Deploy.Options<CashDbContext>(config, service)),
            "Orders" => new OrdersDbContext(Deploy.Options<OrdersDbContext>(config, service)),
            _ => throw new ArgumentException(service),
        };

        // table (schema.name) -> columns the model maps to it (owned types can share a table)
        var model = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var entity in db.Model.GetEntityTypes())
        {
            var table = entity.GetTableName();
            if (table is null) continue;
            var schema = entity.GetSchema() ?? "dbo";
            if (StoreObjectIdentifier.Create(entity, StoreObjectType.Table) is not { } id) continue;
            var columns = model.TryGetValue($"{schema}.{table}", out var set) ? set : model[$"{schema}.{table}"] = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in entity.GetProperties())
                if (p.GetColumnName(id) is { } col) columns.Add(col);
        }

        var problems = new List<string>();
        var conn = db.Database.GetDbConnection();
        await conn.OpenAsync();
        foreach (var (table, columns) in model)
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT c.name, c.is_nullable, c.is_identity, c.is_computed, CASE WHEN c.default_object_id <> 0 THEN 1 ELSE 0 END
                FROM sys.columns c WHERE c.object_id = OBJECT_ID(@t)
                """;
            var p = cmd.CreateParameter(); p.ParameterName = "@t"; p.Value = "[" + table.Replace(".", "].[") + "]"; cmd.Parameters.Add(p);
            var actual = new Dictionary<string, (bool Nullable, bool Identity, bool Computed, bool HasDefault)>(StringComparer.OrdinalIgnoreCase);
            await using (var r = await cmd.ExecuteReaderAsync())
                while (await r.ReadAsync()) actual[r.GetString(0)] = (r.GetBoolean(1), r.GetBoolean(2), r.GetBoolean(3), r.GetInt32(4) == 1);

            if (actual.Count == 0) { problems.Add($"table {table} (used by the model) does not exist"); continue; }
            foreach (var col in columns.Where(c => !actual.ContainsKey(c))) problems.Add($"{table}.{col} (in the model) is missing in the database");
            foreach (var (col, a) in actual.Where(a => !columns.Contains(a.Key) && !a.Value.Nullable && !a.Value.Identity && !a.Value.Computed && !a.Value.HasDefault))
                problems.Add($"{table}.{col} is NOT NULL without a default and unknown to the model, so inserts would fail");
        }
        if (problems.Count > 0)
            throw new InvalidOperationException($"{Deploy.Database(service)}: the EF model and the schema differ:{Environment.NewLine}  " + string.Join(Environment.NewLine + "  ", problems));
        Console.WriteLine($"{Deploy.Database(service)}: EF model matches the schema ({model.Count} tables)");
    }
}
