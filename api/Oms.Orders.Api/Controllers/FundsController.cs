using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Oms.Core.Orders;
using Oms.Core.Domain;
using Oms.ServiceDefaults;

namespace Oms.Orders.Api.Controllers;

public record FundDto(int Id, string Code, string Name, string Category, string Currency, decimal Nav, DateOnly NavDate, decimal MinInvestment, bool IsActive);

public record FundUpsert(
    [Required, MaxLength(20)] string Code,
    [Required, MaxLength(200)] string Name,
    [Required, MaxLength(100)] string Category,
    [Range(0.0001, 1_000_000)] decimal Nav,
    [Range(0, 10_000_000)] decimal MinInvestment,
    bool IsActive);

[ApiController]
[Route("api/orders/funds")]
public class FundsController(OrdersDbContext db) : ControllerBase
{
    [HttpGet, AllowAnonymous]
    public async Task<IEnumerable<FundDto>> List([FromQuery] bool activeOnly = true)
    {
        var q = db.Funds.AsQueryable();
        if (activeOnly) q = q.Where(f => f.IsActive);
        return await q.OrderBy(f => f.Name).Select(f => ToDto(f)).ToListAsync();
    }

    [HttpPost, Authorize(Policies.BackOffice)]
    public async Task<ActionResult<FundDto>> Create(FundUpsert req)
    {
        var code = req.Code.Trim().ToUpperInvariant();
        if (await db.Funds.AnyAsync(f => f.Code == code))
            return Conflict(new ProblemDetails { Status = 409, Title = $"Fund code {code} already exists." });
        var f = new Fund { Code = code };
        Apply(f, req);
        db.Funds.Add(f);
        await db.SaveChangesAsync();
        return ToDto(f);
    }

    [HttpPut("{id:int}"), Authorize(Policies.BackOffice)]
    public async Task<ActionResult<FundDto>> Update(int id, FundUpsert req)
    {
        var f = await db.Funds.FindAsync(id);
        if (f is null) return NotFound();
        Apply(f, req);
        await db.SaveChangesAsync();
        return ToDto(f);
    }

    private static void Apply(Fund f, FundUpsert req)
    {
        if (f.Nav != req.Nav) f.NavDate = DateOnly.FromDateTime(DateTime.UtcNow);
        f.Name = req.Name.Trim();
        f.Category = req.Category.Trim();
        f.Nav = req.Nav;
        f.MinInvestment = req.MinInvestment;
        f.IsActive = req.IsActive;
    }

    private static FundDto ToDto(Fund f) => new(f.Id, f.Code, f.Name, f.Category, f.Currency, f.Nav, f.NavDate, f.MinInvestment, f.IsActive);
}
