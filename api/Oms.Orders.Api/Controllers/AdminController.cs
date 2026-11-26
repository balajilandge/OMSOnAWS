using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Oms.Core.Domain;
using Oms.Core.Orders;
using Oms.ServiceDefaults;

namespace Oms.Orders.Api.Controllers;

public record JobRunDto(int Id, string JobName, DateTime StartedAt, DateTime? FinishedAt, JobRunStatus Status, int ItemsProcessed, string? Message);

/// <summary>Order side of the back-office dashboard; the portal adds the KYC and cash figures from those services.</summary>
public record OrdersDashboardDto(int OrdersPending, int SagasNeedingAttention, decimal AssetsUnderManagement,
    IEnumerable<FundOrderDto> RecentOrders, IEnumerable<JobRunDto> RecentJobs);

public record SagaStepDto(DateTime At, string Step, string? Detail);
public record OrderSagaDto(Guid Id, int OrderId, string OrderNumber, OrderSide Side, decimal? Amount, OrderSagaState State,
    int Attempts, DateTime? DeadlineAt, string? LastError, DateTime CreatedAt, DateTime? CompletedAt, IEnumerable<SagaStepDto> Steps);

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
        var sagas = await OrdersController.SagaStates(db, recent);
        return new OrdersDashboardDto(
            OrdersPending: await db.FundOrders.CountAsync(o => o.Status == FundOrderStatus.Pending || o.Status == FundOrderStatus.AwaitingCash),
            SagasNeedingAttention: await db.OrderSagas.CountAsync(s => s.State == OrderSagaState.NeedsAttention),
            AssetsUnderManagement: Math.Round(aum, 2),
            RecentOrders: recent.Select(o => OrdersController.ToDto(o, o.Customer.FullName, sagas.GetValueOrDefault(o.Id))),
            RecentJobs: await Jobs(5));
    }

    /// <summary>The saga log of one order: state, pending deadline and every step (commands sent, replies, compensation).</summary>
    [HttpGet("orders/{orderId:int}/saga")]
    public async Task<ActionResult<OrderSagaDto>> Saga(int orderId)
    {
        var s = await db.OrderSagas.Include(x => x.Steps).FirstOrDefaultAsync(x => x.OrderId == orderId);
        if (s is null) return NotFound();
        return new OrderSagaDto(s.Id, s.OrderId, s.OrderNumber, s.Side, s.Amount, s.State, s.Attempts, s.DeadlineAt, s.LastError,
            s.CreatedAt, s.CompletedAt, s.Steps.OrderBy(x => x.Id).Select(x => new SagaStepDto(x.At, x.Step, x.Detail)));
    }

    [HttpGet("jobs")]
    public Task<List<JobRunDto>> JobRuns() => Jobs(100);

    private Task<List<JobRunDto>> Jobs(int take) =>
        db.JobRuns.OrderByDescending(j => j.Id).Take(take)
            .Select(j => new JobRunDto(j.Id, j.JobName, j.StartedAt, j.FinishedAt, j.Status, j.ItemsProcessed, j.Message))
            .ToListAsync();
}
