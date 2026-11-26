using System.Reflection;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Microsoft.Extensions.Configuration;
using Oms.Core.Messaging;
using Oms.Core.Tenancy;

namespace Oms.Core.Data;

/// <summary>
/// Base for each microservice's DbContext. Adds:
/// - multi-tenancy: every <see cref="ITenantEntity"/> is filtered to the current tenant and stamped with it on insert;
///   writing another tenant's row throws;
/// - the transactional outbox (events saved with the business change) and the inbox of processed messages.
/// </summary>
public abstract class OmsDbContextBase(DbContextOptions options, ITenantContext? tenant) : DbContext(options)
{
    public DbSet<OutboxMessage> Outbox => Set<OutboxMessage>();
    public DbSet<ProcessedMessage> ProcessedMessages => Set<ProcessedMessage>();

    /// <summary>Current tenant (evaluated on every query). No tenant = no tenant rows (fail closed).</summary>
    public string? CurrentTenant => tenant?.Tenant;

    protected abstract void ConfigureModel(ModelBuilder b);

    protected override void ConfigureConventions(ModelConfigurationBuilder c)
    {
        // Timestamps are stored as UTC; mark them as such when read back so JSON carries a "Z" suffix.
        c.Properties<DateTime>().HaveConversion<UtcDateTimeConverter>();
        c.Properties<decimal>().HavePrecision(18, 2);
        c.Properties<Enum>().HaveConversion<string>().HaveMaxLength(20);
        c.Properties<string>().HaveMaxLength(256);
    }

    private sealed class UtcDateTimeConverter() : ValueConverter<DateTime, DateTime>(
        v => v.ToUniversalTime(), v => DateTime.SpecifyKind(v, DateTimeKind.Utc));

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<OutboxMessage>(e =>
        {
            e.ToTable("OutboxMessages");
            e.HasIndex(x => x.MessageId).IsUnique();
            e.HasIndex(x => new { x.SentAt, x.Id });
            e.Property(x => x.Type).HasMaxLength(100);
            e.Property(x => x.Tenant).HasMaxLength(8);
            e.Property(x => x.Payload).HasColumnType("nvarchar(max)");
            e.Property(x => x.LastError).HasMaxLength(1000);
            e.Property(x => x.TraceParent).HasMaxLength(64);
        });
        b.Entity<ProcessedMessage>(e =>
        {
            e.ToTable("ProcessedMessages");
            e.HasKey(x => x.MessageId);
            e.Property(x => x.Type).HasMaxLength(100);
        });

        ConfigureModel(b);

        var apply = typeof(OmsDbContextBase).GetMethod(nameof(ApplyTenantFilter), BindingFlags.NonPublic | BindingFlags.Instance)!;
        foreach (var type in b.Model.GetEntityTypes().Where(t => t.BaseType is null && typeof(ITenantEntity).IsAssignableFrom(t.ClrType)).ToList())
            apply.MakeGenericMethod(type.ClrType).Invoke(this, [b]);
    }

    private void ApplyTenantFilter<T>(ModelBuilder b) where T : class, ITenantEntity
    {
        b.Entity<T>().HasQueryFilter(e => e.TenantId == CurrentTenant);
        b.Entity<T>().Property(e => e.TenantId).HasMaxLength(8).IsRequired();
        b.Entity<T>().HasIndex(e => e.TenantId);
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        StampTenant();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken ct = default)
    {
        StampTenant();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, ct);
    }

    private void StampTenant()
    {
        foreach (var entry in ChangeTracker.Entries<ITenantEntity>())
        {
            var row = entry.Entity;
            switch (entry.State)
            {
                case EntityState.Added when string.IsNullOrEmpty(row.TenantId):
                    row.TenantId = CurrentTenant ?? throw new InvalidOperationException($"No tenant set for new {entry.Metadata.ClrType.Name}.");
                    break;
                case EntityState.Added or EntityState.Modified or EntityState.Deleted
                    when CurrentTenant is not null && row.TenantId != CurrentTenant:
                    throw new InvalidOperationException($"Cross-tenant write blocked: {entry.Metadata.ClrType.Name} belongs to {row.TenantId}, current tenant is {CurrentTenant}.");
            }
        }
    }
}

public static class OmsDatabase
{
    /// <summary>
    /// Connection string for one service database: ConnectionStrings:{name}, with the password supplied separately as
    /// Database:Passwords:{name} (from Secrets Manager on AWS) so it never sits in a template or in GitHub.
    /// </summary>
    public static string ConnectionString(IConfiguration config, string name)
    {
        var baseCs = config.GetConnectionString(name);
        if (string.IsNullOrWhiteSpace(baseCs)) throw new InvalidOperationException($"ConnectionStrings:{name} is not configured.");
        var cs = new SqlConnectionStringBuilder(baseCs);
        var password = config[$"Database:Passwords:{name}"];
        if (!string.IsNullOrEmpty(password)) cs.Password = password;
        return cs.ConnectionString;
    }
}
