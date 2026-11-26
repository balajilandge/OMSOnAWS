using Microsoft.EntityFrameworkCore;
using Oms.Core.Data;
using Oms.Core.Domain;
using Oms.Core.Tenancy;

namespace Oms.Core.Kyc;

/// <summary>The KYC service's customer record. Id = the customer id issued by the Auth service. KYC owns the KYC status.</summary>
public class Customer : ITenantEntity
{
    public int Id { get; set; }
    public string TenantId { get; set; } = "";
    public string FullName { get; set; } = "";
    public string Email { get; set; } = "";
    public string? Phone { get; set; }
    public KycStatus KycStatus { get; set; } = KycStatus.NotSubmitted;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public List<KycApplication> Applications { get; set; } = [];

    public string CustomerNumber => $"C{Id:D6}";
}

public class KycApplication : ITenantEntity
{
    public int Id { get; set; }
    public string TenantId { get; set; } = "";
    public int CustomerId { get; set; }
    public Customer Customer { get; set; } = null!;
    public string NationalId { get; set; } = "";
    public DateOnly DateOfBirth { get; set; }
    public string Nationality { get; set; } = "";
    public string Address { get; set; } = "";
    public string Occupation { get; set; } = "";
    public string SourceOfFunds { get; set; } = "";
    public decimal AnnualIncome { get; set; }
    public KycApplicationStatus Status { get; set; } = KycApplicationStatus.Pending;
    public string? ReviewNotes { get; set; }
    public string? ReviewedBy { get; set; }
    public DateTime SubmittedAt { get; set; } = DateTime.UtcNow;
    public DateTime? ReviewedAt { get; set; }
}

public class KycDbContext(DbContextOptions<KycDbContext> options, ITenantContext? tenant = null) : OmsDbContextBase(options, tenant)
{
    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<KycApplication> KycApplications => Set<KycApplication>();

    protected override void ConfigureModel(ModelBuilder b)
    {
        b.Entity<Customer>(e =>
        {
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Phone).HasMaxLength(50);
            e.HasIndex(x => new { x.TenantId, x.KycStatus });
            e.Ignore(x => x.CustomerNumber);
        });
        b.Entity<KycApplication>(e =>
        {
            e.Property(x => x.NationalId).HasMaxLength(30);
            e.Property(x => x.Address).HasMaxLength(500);
            e.Property(x => x.ReviewNotes).HasMaxLength(1000);
            e.HasOne(x => x.Customer).WithMany(c => c.Applications).HasForeignKey(x => x.CustomerId);
            e.HasIndex(x => new { x.TenantId, x.Status });
        });
    }
}
