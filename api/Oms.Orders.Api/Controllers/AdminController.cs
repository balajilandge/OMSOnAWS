using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Oms.Core.Data;
using Oms.Core.Domain;
using Oms.ServiceDefaults;

namespace Oms.Orders.Api.Controllers;

public record JobRunDto(int Id, string JobName, DateTime StartedAt, DateTime? FinishedAt, JobRunStatus Status, int ItemsProcessed, string? Message);

public record BackOfficeDashboard(
    int Customers, int KycPending, int OrdersPending, int DepositsPending, int WithdrawalsPending,
    decimal CashHeld, decimal AssetsUnderManagement, IEnumerable<FundOrderDto> RecentOrders, IEnumerable<JobRunDto> RecentJobs);

/// <summary>Back-office overview. Reads across domains because all services share one database for now.</summary>
[ApiController]
[Route("api/orders/admin")]
[Authorize(Policies.BackOffice)]
public class AdminController(OmsDbContext db) : ControllerBase
{
    [HttpGet("dashboard")]
    public async Task<BackOfficeDashboard> Dashboard()
    {
        var pendingCash = await db.CashRequests.Where(r => r.Status == CashRequestStatus.Pending)
            .GroupBy(r => r.Type).Select(g => new { g.Key, Count = g.Count() }).ToListAsync();
        var aum = await db.Holdings.SumAsync(h => (decimal?)h.Units * h.Fund.Nav) ?? 0;
        var recent = await db.FundOrders.Include(o => o.Fund).Include(o => o.Customer).OrderByDescending(o => o.Id).Take(8).ToListAsync();

        return new BackOfficeDashboard(
            Customers: await db.Customers.CountAsync(),
            KycPending: await db.KycApplications.CountAsync(a => a.Status == KycApplicationStatus.Pending),
            OrdersPending: await db.FundOrders.CountAsync(o => o.Status == FundOrderStatus.Pending),
            DepositsPending: pendingCash.FirstOrDefault(x => x.Key == CashRequestType.Deposit)?.Count ?? 0,
            WithdrawalsPending: pendingCash.FirstOrDefault(x => x.Key == CashRequestType.Withdrawal)?.Count ?? 0,
            CashHeld: await db.CashAccounts.SumAsync(a => (decimal?)a.Balance) ?? 0,
            AssetsUnderManagement: Math.Round(aum, 2),
            RecentOrders: recent.Select(o => OrdersController.ToDto(o, o.Customer.FullName)),
            RecentJobs: await Jobs(5));
    }

    [HttpGet("jobs")]
    public Task<List<JobRunDto>> JobRuns() => Jobs(100);

    private Task<List<JobRunDto>> Jobs(int take) =>
        db.JobRuns.OrderByDescending(j => j.Id).Take(take)
            .Select(j => new JobRunDto(j.Id, j.JobName, j.StartedAt, j.FinishedAt, j.Status, j.ItemsProcessed, j.Message))
            .ToListAsync();
}
