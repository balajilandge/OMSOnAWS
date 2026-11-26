namespace Oms.Core.Tenancy;

/// <param name="MfaRequired">Sign-in needs a one-time code sent by SMS (customers and back office).</param>
public sealed record TenantInfo(string Code, string Name, bool MfaRequired = true);

/// <summary>
/// The SaaS tenants (client firms). Each has its own portal URLs; every tenant-owned row carries its code and is
/// filtered automatically. Onboarding a client = add it here + its CloudFront distributions + its back-office secret.
/// </summary>
public static class Tenants
{
    public static readonly TenantInfo[] All =
    [
        new("ALC", "Alpha Capital"),
        new("ARC", "Al Rajhi Capital"),
    ];

    public static TenantInfo? Find(string? code) =>
        All.FirstOrDefault(t => string.Equals(t.Code, code?.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>HTTP header carrying the tenant (set by each tenant's CloudFront distribution and by the portals).</summary>
    public const string Header = "X-Oms-Tenant";
}

/// <summary>Marks a row owned by one tenant. <see cref="Data.OmsDbContextBase"/> filters and stamps it.</summary>
public interface ITenantEntity
{
    string TenantId { get; set; }
}

public interface ITenantContext
{
    string? Tenant { get; }
}

/// <summary>The tenant of the current request, message or job iteration (scoped).</summary>
public sealed class TenantContext : ITenantContext
{
    public string? Tenant { get; private set; }

    public void Set(string? code)
    {
        if (code is null) { Tenant = null; return; }
        Tenant = Tenants.Find(code)?.Code ?? throw new InvalidOperationException($"Unknown tenant '{code}'.");
    }
}
