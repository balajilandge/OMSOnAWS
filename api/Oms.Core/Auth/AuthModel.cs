using Microsoft.EntityFrameworkCore;
using Oms.Core.Data;
using Oms.Core.Domain;
using Oms.Core.Tenancy;

namespace Oms.Core.Auth;

/// <summary>A login: either a customer (linked to <see cref="Customer"/>) or a back-office user of one tenant.</summary>
public class AppUser : ITenantEntity
{
    public int Id { get; set; }
    public string TenantId { get; set; } = "";
    public string Email { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    public string FullName { get; set; } = "";
    public UserRole Role { get; set; }
    public int? CustomerId { get; set; }
    public Customer? Customer { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? LastLoginAt { get; set; }
}

/// <summary>
/// Customer identity. The Auth service issues customer ids (used by every other service); the KYC status is a copy
/// kept current from KycStatusChanged events.
/// </summary>
public class Customer : ITenantEntity
{
    public int Id { get; set; }
    public string TenantId { get; set; } = "";
    public string FullName { get; set; } = "";
    public string Email { get; set; } = "";
    public string? Phone { get; set; }
    public KycStatus KycStatus { get; set; } = KycStatus.NotSubmitted;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public string CustomerNumber => $"C{Id:D6}";
}

public class AuthDbContext(DbContextOptions<AuthDbContext> options, ITenantContext? tenant = null) : OmsDbContextBase(options, tenant)
{
    public DbSet<AppUser> Users => Set<AppUser>();
    public DbSet<Customer> Customers => Set<Customer>();

    protected override void ConfigureModel(ModelBuilder b)
    {
        b.Entity<AppUser>(e =>
        {
            e.HasIndex(x => new { x.TenantId, x.Email }).IsUnique();
            e.Property(x => x.PasswordHash).HasMaxLength(200);
            e.HasOne(x => x.Customer).WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<Customer>(e =>
        {
            e.HasIndex(x => new { x.TenantId, x.Email }).IsUnique();
            e.Property(x => x.Phone).HasMaxLength(50);
            e.Ignore(x => x.CustomerNumber);
        });
    }
}

public static class AuthReferenceData
{
    /// <summary>Creates the tenant's first back-office user if missing. The tenant context must be set to <paramref name="tenant"/>.</summary>
    public static async Task<string?> SeedAdminAsync(AuthDbContext db, string tenant, string? email, string? password)
    {
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password)) return null;
        email = email.Trim().ToLowerInvariant();
        if (await db.Users.AnyAsync(u => u.Email == email)) return null;
        db.Users.Add(new AppUser
        {
            TenantId = tenant,
            Email = email,
            FullName = "Back Office Admin",
            Role = UserRole.BackOffice,
            PasswordHash = PasswordHasher.Hash(password),
        });
        await db.SaveChangesAsync();
        return $"back-office user {email}";
    }
}
