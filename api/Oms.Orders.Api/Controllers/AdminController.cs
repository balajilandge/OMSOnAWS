using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Oms.Core.Domain;
using Oms.Core.Orders;
using Oms.ServiceDefaults;

namespace Oms.Orders.Api.Controllers;

public record JobRunDto(int Id, string JobName, DateTime StartedAt, DateTime? FinishedAt, JobRunStatus Status, int ItemsProcessed, string? Message);

/// <summary>Order side of the back-office dashboard; the portal adds the KYC and cash figures from those services.</summary>
public record OrdersDashboardDto(int OrdersPending, decimal AssetsUnderManagement, IEnumerable<FundOrderDto> RecentOrders, IEnumerable<JobRunDto> RecentJobs);

[ApiController]
[Route("api/orders/admin")]
[Authorize(Policies.BackOffice)]
public class AdminController(OrdersDbContext db) : ControllerBase
{
    [HttpGet("dashboard")]
    public async Task<OrdersDashboardDto> Dashboard()
    {
        var aum = await db.Holdings.SumAsync(h => (decimal?)h.Units * h.Fund.Nav) ?? 0;
        var recent = await db.FundOrders.Include(o => o.Fund).Include(o => o.Customer).OrderByDescending(o => o.Id).Take(8).ToListAsync();
        return new OrdersDashboardDto(
            OrdersPending: await db.FundOrders.CountAsync(o => o.Status == FundOrderStatus.Pending || o.Status == FundOrderStatus.AwaitingCash),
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
