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
    /// <summary>Mobile number (E.164) for sign-in codes and SMS; verified by a one-time code.</summary>
    public string? Phone { get; set; }
    public bool PhoneVerified { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? LastLoginAt { get; set; }
}

public enum OtpPurpose { Login, PhoneVerification }

/// <summary>
/// A one-time code sent by SMS (sign-in MFA or mobile verification). Only an HMAC of the code is stored. Limits: valid
/// 5 minutes, 5 wrong attempts, 3 re-sends at least 60 seconds apart.
/// </summary>
public class OtpChallenge : ITenantEntity
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string TenantId { get; set; } = "";
    public int UserId { get; set; }
    public OtpPurpose Purpose { get; set; }
    public string CodeHash { get; set; } = "";
    public DateTime ExpiresAt { get; set; }
    public int FailedAttempts { get; set; }
    public int Resends { get; set; }
    public DateTime LastSentAt { get; set; } = DateTime.UtcNow;
    public DateTime? ConsumedAt { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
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
    public DbSet<OtpChallenge> OtpChallenges => Set<OtpChallenge>();

    protected override void ConfigureModel(ModelBuilder b)
    {
        b.Entity<AppUser>(e =>
        {
            e.HasIndex(x => new { x.TenantId, x.Email }).IsUnique();
            e.Property(x => x.PasswordHash).HasMaxLength(200);
            e.Property(x => x.Phone).HasMaxLength(20);
            e.HasOne(x => x.Customer).WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<OtpChallenge>(e =>
        {
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.CodeHash).HasMaxLength(100);
            e.HasIndex(x => new { x.TenantId, x.UserId, x.CreatedAt });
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
    public static async Task<string?> SeedAdminAsync(AuthDbContext db, string tenant, string? email, string? password, string? phone = null)
    {
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password)) return null;
        email = email.Trim().ToLowerInvariant();
        var existing = await db.Users.FirstOrDefaultAsync(u => u.Email == email);
        if (existing is not null)
        {
            // Sign-in MFA needs a mobile number: give an existing admin the configured one if it has none.
            if (existing.Phone is null && !string.IsNullOrWhiteSpace(phone))
            {
                existing.Phone = phone.Trim();
                existing.PhoneVerified = true;
                await db.SaveChangesAsync();
                return $"mobile number for {email}";
            }
            return null;
        }
        db.Users.Add(new AppUser
        {
            TenantId = tenant,
            Email = email,
            FullName = "Back Office Admin",
            Role = UserRole.BackOffice,
            PasswordHash = PasswordHasher.Hash(password),
            Phone = string.IsNullOrWhiteSpace(phone) ? null : phone.Trim(),
            PhoneVerified = !string.IsNullOrWhiteSpace(phone),
        });
        await db.SaveChangesAsync();
        return $"back-office user {email}";
    }
}
