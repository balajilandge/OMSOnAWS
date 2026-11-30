namespace Oms.Core.Tenancy;

/// <param name="MfaRequired">Sign-in needs a one-time code sent by SMS (customers and back office).</param>
/// <param name="SmsSenderId">Sender shown on SMS texts (falls back to "OMS").</param>
/// <param name="AdminEmail">First back-office login. The password is generated into Secrets Manager.</param>
/// <param name="AdminPhone">Mobile number of the first back-office login (needed for the SMS sign-in code).</param>
/// <param name="Funds">Starting fund list, added by the DB deploy task when missing.</param>
public sealed record TenantInfo(string Code, string Name, string Accent = "#64748b", string? SmsSenderId = null, bool MfaRequired = true,
    string? AdminEmail = null, string? AdminPhone = null, TenantFund[]? Funds = null);

public sealed record TenantFund(string Code, string Name, string Category, decimal Nav, decimal MinInvestment);

/// <summary>
/// The SaaS tenants (client firms), read from tenants.json (embedded in this assembly; also read by infra/gen_stack.py and
/// infra/scripts/release.sh). Each tenant has its own portal URLs; every tenant-owned row carries its code and is filtered
/// automatically. Onboarding a client = add it to tenants.json and push (see docs: Adding a new tenant).
/// </summary>
public static class Tenants
{
    public static readonly TenantInfo[] All = Load();

    private static TenantInfo[] Load()
    {
        using var stream = typeof(Tenants).Assembly.GetManifestResourceStream("tenants.json")
            ?? throw new InvalidOperationException("tenants.json is not embedded in Oms.Core.");
        var list = System.Text.Json.JsonSerializer.Deserialize<TenantInfo[]>(stream,
            new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web)) ?? [];
        if (list.Length == 0) throw new InvalidOperationException("tenants.json has no tenants.");
        foreach (var t in list)
            if (!System.Text.RegularExpressions.Regex.IsMatch(t.Code ?? "", "^[A-Z][A-Z0-9]{1,7}$"))
                throw new InvalidOperationException($"tenants.json: tenant code '{t.Code}' must be 2 to 8 upper-case letters or digits, starting with a letter.");
        var duplicate = list.GroupBy(t => t.Code).FirstOrDefault(g => g.Count() > 1);
        if (duplicate is not null) throw new InvalidOperationException($"tenants.json: duplicate tenant code '{duplicate.Key}'.");
        return list;
    }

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
