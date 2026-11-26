using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Oms.Core.Domain;
using Oms.Core.Kyc;
using Oms.Core.Messaging;
using Oms.ServiceDefaults;

namespace Oms.Kyc.Api.Controllers;

public record KycSubmission(
    [Required, MaxLength(30)] string NationalId,
    [Required] DateOnly DateOfBirth,
    [Required, MaxLength(100)] string Nationality,
    [Required, MaxLength(500)] string Address,
    [Required, MaxLength(100)] string Occupation,
    [Required, MaxLength(100)] string SourceOfFunds,
    [Range(0, 1_000_000_000)] decimal AnnualIncome);

public record ReviewRequest([MaxLength(1000)] string? Notes);

public record KycApplicationDto(
    int Id, int CustomerId, string CustomerNumber, string CustomerName, string CustomerEmail,
    string NationalId, DateOnly DateOfBirth, string Nationality, string Address, string Occupation,
    string SourceOfFunds, decimal AnnualIncome, KycApplicationStatus Status, string? ReviewNotes,
    string? ReviewedBy, DateTime SubmittedAt, DateTime? ReviewedAt);

public record MyKycDto(KycStatus KycStatus, KycApplicationDto? Application);

public record CustomerDto(int Id, string CustomerNumber, string FullName, string Email, string? Phone, KycStatus KycStatus, DateTime CreatedAt);

public record KycStatsDto(int Customers, int KycPending);

[ApiController]
[Route("api/kyc")]
public class KycController(KycDbContext db, IEventPublisher events) : ControllerBase
{
    // ---------- Customer (onboarding app) ----------

    [HttpGet("me"), Authorize(Policies.Customer)]
    public async Task<ActionResult<MyKycDto>> Mine()
    {
        var customer = await db.Customers.FindAsync(User.CustomerId());
        if (customer is null) return new MyKycDto(KycStatus.NotSubmitted, null);   // CustomerRegistered not processed yet
        var latest = await Applications().Where(a => a.CustomerId == customer.Id).OrderByDescending(a => a.Id).FirstOrDefaultAsync();
        return new MyKycDto(customer.KycStatus, latest is null ? null : ToDto(latest));
    }

    [HttpPost("me"), Authorize(Policies.Customer)]
    public async Task<ActionResult<MyKycDto>> Submit(KycSubmission req)
    {
        var customer = await db.Customers.FindAsync(User.CustomerId());
        if (customer is null)
        {
            // Submitted before the CustomerRegistered event arrived: create the record from the token; the event updates it later.
            customer = new Customer
            {
                Id = User.CustomerId(),
                FullName = User.FindFirstValue(OmsClaims.Name) ?? "",
                Email = User.FindFirstValue(OmsClaims.Email) ?? "",
            };
            db.Customers.Add(customer);
        }
        if (customer.KycStatus is KycStatus.Pending or KycStatus.Approved)
            throw new BusinessRuleException($"Your KYC is already {customer.KycStatus.ToString().ToLowerInvariant()}.");
        if (req.DateOfBirth > DateOnly.FromDateTime(DateTime.UtcNow.AddYears(-18)))
            throw new BusinessRuleException("You must be at least 18 years old.");

        db.KycApplications.Add(new KycApplication
        {
            CustomerId = customer.Id,
            NationalId = req.NationalId.Trim(), DateOfBirth = req.DateOfBirth, Nationality = req.Nationality.Trim(),
            Address = req.Address.Trim(), Occupation = req.Occupation.Trim(), SourceOfFunds = req.SourceOfFunds.Trim(),
            AnnualIncome = req.AnnualIncome,
        });
        customer.KycStatus = KycStatus.Pending;
        events.Publish(new KycStatusChanged(customer.Id, customer.FullName, customer.Email, KycStatus.Pending));
        await db.SaveChangesAsync();
        return await Mine();
    }

    // ---------- Back office ----------

    [HttpGet("applications"), Authorize(Policies.BackOffice)]
    public async Task<IEnumerable<KycApplicationDto>> List([FromQuery] KycApplicationStatus? status)
    {
        var q = Applications();
        if (status is not null) q = q.Where(a => a.Status == status);
        return (await q.OrderByDescending(a => a.SubmittedAt).Take(200).ToListAsync()).Select(ToDto);
    }

    [HttpGet("applications/{id:int}"), Authorize(Policies.BackOffice)]
    public async Task<ActionResult<KycApplicationDto>> Get(int id)
    {
        var a = await Applications().FirstOrDefaultAsync(a => a.Id == id);
        return a is null ? NotFound() : ToDto(a);
    }

    /// <summary>Approves the application. KycStatusChanged lets the Cash service open the account and Orders allow trading.</summary>
    [HttpPost("applications/{id:int}/approve"), Authorize(Policies.BackOffice)]
    public async Task<ActionResult<KycApplicationDto>> Approve(int id, ReviewRequest req) =>
        await Review(id, approve: true, req.Notes);

    [HttpPost("applications/{id:int}/reject"), Authorize(Policies.BackOffice)]
    public async Task<ActionResult<KycApplicationDto>> Reject(int id, ReviewRequest req)
    {
        if (string.IsNullOrWhiteSpace(req.Notes)) throw new BusinessRuleException("Give a reason for the rejection.");
        return await Review(id, approve: false, req.Notes);
    }

    [HttpGet("customers"), Authorize(Policies.BackOffice)]
    public async Task<IEnumerable<CustomerDto>> Customers([FromQuery] string? search)
    {
        var q = db.Customers.AsQueryable();
        if (!string.IsNullOrWhiteSpace(search))
            q = q.Where(c => c.FullName.Contains(search) || c.Email.Contains(search));
        var list = await q.OrderByDescending(c => c.CreatedAt).Take(500).ToListAsync();
        return list.Select(c => new CustomerDto(c.Id, c.CustomerNumber, c.FullName, c.Email, c.Phone, c.KycStatus, c.CreatedAt));
    }

    [HttpGet("admin/stats"), Authorize(Policies.BackOffice)]
    public async Task<KycStatsDto> Stats() => new(
        await db.Customers.CountAsync(),
        await db.KycApplications.CountAsync(a => a.Status == KycApplicationStatus.Pending));

    private async Task<ActionResult<KycApplicationDto>> Review(int id, bool approve, string? notes)
    {
        var a = await Applications().FirstOrDefaultAsync(a => a.Id == id);
        if (a is null) return NotFound();
        if (a.Status != KycApplicationStatus.Pending) throw new BusinessRuleException("This application has already been reviewed.");

        a.Status = approve ? KycApplicationStatus.Approved : KycApplicationStatus.Rejected;
        a.ReviewNotes = notes?.Trim();
        a.ReviewedBy = User.Identity?.Name;
        a.ReviewedAt = DateTime.UtcNow;
        a.Customer.KycStatus = approve ? KycStatus.Approved : KycStatus.Rejected;
        events.Publish(new KycStatusChanged(a.CustomerId, a.Customer.FullName, a.Customer.Email, a.Customer.KycStatus));
        await db.SaveChangesAsync();
        return ToDto(a);
    }

    private IQueryable<KycApplication> Applications() => db.KycApplications.Include(a => a.Customer);

    private static KycApplicationDto ToDto(KycApplication a) => new(
        a.Id, a.CustomerId, a.Customer.CustomerNumber, a.Customer.FullName, a.Customer.Email, a.NationalId, a.DateOfBirth,
        a.Nationality, a.Address, a.Occupation, a.SourceOfFunds, a.AnnualIncome, a.Status, a.ReviewNotes, a.ReviewedBy,
        a.SubmittedAt, a.ReviewedAt);
}
