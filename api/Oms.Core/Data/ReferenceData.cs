using Microsoft.EntityFrameworkCore;
using Oms.Core.Domain;

namespace Oms.Core.Data;

/// <summary>Reference data the system needs to run: the fund list and the first back-office user. Safe to re-run.</summary>
public static class ReferenceData
{
    private static readonly Fund[] Funds =
    [
        new() { Code = "ALSEQ", Name = "Alpha Saudi Equity Fund", Category = "Equity", Nav = 12.4500m, MinInvestment = 1000 },
        new() { Code = "ALMUR", Name = "Alpha SAR Murabaha Fund", Category = "Money Market", Nav = 10.0820m, MinInvestment = 500 },
        new() { Code = "ALGCC", Name = "Alpha GCC Income Fund", Category = "Fixed Income", Nav = 9.8710m, MinInvestment = 1000 },
        new() { Code = "ALSUK", Name = "Alpha Global Sukuk Fund", Category = "Sukuk", Nav = 11.2030m, MinInvestment = 2000 },
        new() { Code = "ALBAL", Name = "Alpha Balanced Growth Fund", Category = "Multi-Asset", Nav = 15.6600m, MinInvestment = 1000 },
    ];

    public static async Task<string> SeedAsync(OmsDbContext db, string? adminEmail, string? adminPassword)
    {
        var log = new List<string>();
        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        var existing = await db.Funds.Select(f => f.Code).ToListAsync();
        foreach (var f in Funds.Where(f => !existing.Contains(f.Code)))
        {
            db.Funds.Add(new Fund { Code = f.Code, Name = f.Name, Category = f.Category, Nav = f.Nav, NavDate = today, MinInvestment = f.MinInvestment });
            log.Add($"fund {f.Code}");
        }

        if (!string.IsNullOrWhiteSpace(adminEmail) && !string.IsNullOrWhiteSpace(adminPassword)
            && !await db.Users.AnyAsync(u => u.Email == adminEmail))
        {
            db.Users.Add(new AppUser
            {
                Email = adminEmail.Trim().ToLowerInvariant(),
                FullName = "Back Office Admin",
                Role = UserRole.BackOffice,
                PasswordHash = PasswordHasher.Hash(adminPassword),
            });
            log.Add($"back-office user {adminEmail}");
        }

        await db.SaveChangesAsync();
        return log.Count == 0 ? "reference data already present" : "added " + string.Join(", ", log);
    }
}
