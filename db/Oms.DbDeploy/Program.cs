using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Oms.Core.Data;

// Applies pending EF Core migrations, then reference data (funds, first back-office user).
// Exit code 0 = database is up to date; non-zero = failed (the deploy pipeline stops and does not switch the apps).
if (EF.IsDesignTime) return 0; // `dotnet ef` loads this assembly; it uses DesignTimeFactory instead.

var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { Args = args, ContentRootPath = AppContext.BaseDirectory });
var config = builder.Configuration;
var options = DbOptions.Create(config);

await using var db = new OmsDbContext(options);
var pending = (await db.Database.GetPendingMigrationsAsync()).ToList();
Console.WriteLine(pending.Count == 0 ? "No pending migrations." : $"Applying {pending.Count} migration(s): {string.Join(", ", pending)}");
await db.Database.MigrateAsync();

Console.WriteLine("Reference data: " + await ReferenceData.SeedAsync(db, config["Seed:AdminEmail"], config["Seed:AdminPassword"]));
Console.WriteLine("Applied migrations: " + string.Join(", ", await db.Database.GetAppliedMigrationsAsync()));
return 0;

static class DbOptions
{
    public static DbContextOptions<OmsDbContext> Create(IConfiguration config)
    {
        var cs = OmsDatabase.ConnectionString(config.GetConnectionString("OmsDb"), config["Database:Password"]);
        return new DbContextOptionsBuilder<OmsDbContext>()
            .UseSqlServer(cs, sql => sql.CommandTimeout(600))
            .Options;
    }
}

/// <summary>Used by `dotnet ef` (migrations add / script) at design time.</summary>
public class DesignTimeFactory : IDesignTimeDbContextFactory<OmsDbContext>
{
    public OmsDbContext CreateDbContext(string[] args)
    {
        var config = new ConfigurationBuilder()
            .SetBasePath(AppContext.BaseDirectory)
            .AddJsonFile("appsettings.json", optional: true)
            .AddJsonFile("appsettings.Development.json", optional: true)
            .AddEnvironmentVariables()
            .Build();
        return new OmsDbContext(DbOptions.Create(config));
    }
}
