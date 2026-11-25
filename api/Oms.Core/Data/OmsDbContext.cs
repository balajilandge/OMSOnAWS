using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Oms.Core.Domain;

namespace Oms.Core.Data;

public class OmsDbContext(DbContextOptions<OmsDbContext> options) : DbContext(options)
{
    public DbSet<AppUser> Users => Set<AppUser>();
    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<KycApplication> KycApplications => Set<KycApplication>();
    public DbSet<CashAccount> CashAccounts => Set<CashAccount>();
    public DbSet<CashTransaction> CashTransactions => Set<CashTransaction>();
    public DbSet<CashRequest> CashRequests => Set<CashRequest>();
    public DbSet<Fund> Funds => Set<Fund>();
    public DbSet<FundOrder> FundOrders => Set<FundOrder>();
    public DbSet<Holding> Holdings => Set<Holding>();
    public DbSet<JobRun> JobRuns => Set<JobRun>();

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
        b.Entity<AppUser>(e =>
        {
            e.HasIndex(x => x.Email).IsUnique();
            e.Property(x => x.PasswordHash).HasMaxLength(200);
            e.HasOne(x => x.Customer).WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<Customer>(e =>
        {
            e.HasIndex(x => x.Email).IsUnique();
            e.Property(x => x.Phone).HasMaxLength(50);
            e.Ignore(x => x.CustomerNumber);
        });

        b.Entity<KycApplication>(e =>
        {
            e.Property(x => x.NationalId).HasMaxLength(30);
            e.Property(x => x.Address).HasMaxLength(500);
            e.Property(x => x.ReviewNotes).HasMaxLength(1000);
            e.HasOne(x => x.Customer).WithMany(c => c.KycApplications).HasForeignKey(x => x.CustomerId);
            e.HasIndex(x => x.Status);
        });

        b.Entity<CashAccount>(e =>
        {
            e.HasIndex(x => x.CustomerId).IsUnique();
            e.HasOne(x => x.Customer).WithOne(c => c.CashAccount).HasForeignKey<CashAccount>(x => x.CustomerId);
            e.Property(x => x.Currency).HasMaxLength(3);
            e.Property(x => x.RowVersion).IsRowVersion();
            e.Ignore(x => x.Available);
            e.Ignore(x => x.AccountNumber);
        });

        b.Entity<CashTransaction>(e =>
        {
            e.HasOne<CashAccount>().WithMany(a => a.Transactions).HasForeignKey(x => x.CashAccountId);
            e.HasIndex(x => new { x.CashAccountId, x.CreatedAt });
        });

        b.Entity<CashRequest>(e =>
        {
            e.HasOne(x => x.CashAccount).WithMany().HasForeignKey(x => x.CashAccountId);
            e.Property(x => x.Iban).HasMaxLength(34);
            e.HasIndex(x => new { x.Type, x.Status });
        });

        b.Entity<Fund>(e =>
        {
            e.HasIndex(x => x.Code).IsUnique();
            e.Property(x => x.Code).HasMaxLength(20);
            e.Property(x => x.Currency).HasMaxLength(3);
            e.Property(x => x.Nav).HasPrecision(18, 4);
        });

        b.Entity<FundOrder>(e =>
        {
            e.HasOne(x => x.Customer).WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Fund).WithMany().HasForeignKey(x => x.FundId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Units).HasPrecision(18, 4);
            e.Property(x => x.Nav).HasPrecision(18, 4);
            e.HasIndex(x => x.Status);
            e.Ignore(x => x.OrderNumber);
        });

        b.Entity<Holding>(e =>
        {
            e.HasIndex(x => new { x.CustomerId, x.FundId }).IsUnique();
            e.HasOne<Customer>().WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Fund).WithMany().HasForeignKey(x => x.FundId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Units).HasPrecision(18, 4);
            e.Property(x => x.RowVersion).IsRowVersion();
        });

        b.Entity<JobRun>(e =>
        {
            e.Property(x => x.JobName).HasMaxLength(50);
            e.Property(x => x.Message).HasMaxLength(2000);
            e.HasIndex(x => x.StartedAt);
        });
    }
}

public static class OmsDatabase
{
    /// <summary>
    /// Builds the SQL connection string. On AWS the password is supplied separately (Database:Password,
    /// from Secrets Manager) so it never sits in a template or in GitHub.
    /// </summary>
    public static string ConnectionString(string? baseConnectionString, string? password)
    {
        if (string.IsNullOrWhiteSpace(baseConnectionString))
            throw new InvalidOperationException("ConnectionStrings:OmsDb is not configured.");
        var cs = new SqlConnectionStringBuilder(baseConnectionString);
        if (!string.IsNullOrEmpty(password)) cs.Password = password;
        return cs.ConnectionString;
    }
}
