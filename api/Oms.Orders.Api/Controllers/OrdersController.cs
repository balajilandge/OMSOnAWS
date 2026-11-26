using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Oms.Core.Domain;
using Oms.Core.Messaging;
using Oms.Core.Orders;
using Oms.ServiceDefaults;

namespace Oms.Orders.Api.Controllers;

public record PlaceOrderRequest(int FundId, OrderSide Side, [Range(0.01, 100_000_000)] decimal? Amount, [Range(0.0001, 100_000_000)] decimal? Units);

public record FundOrderDto(
    int Id, string OrderNumber, int CustomerId, string? CustomerName, int FundId, string FundCode, string FundName,
    OrderSide Side, decimal? Amount, decimal? Units, decimal? Nav, FundOrderStatus Status, string? StatusReason,
    DateTime CreatedAt, DateTime? ExecutedAt, OrderSagaState? Saga);

public record HoldingDto(int FundId, string FundCode, string FundName, decimal Units, decimal Nav, DateOnly NavDate, decimal MarketValue);

/// <summary>Holdings side of the portfolio; the portal adds the cash side from the Cash service.</summary>
public record PortfolioDto(string Currency, decimal HoldingsValue, IEnumerable<HoldingDto> Holdings, IEnumerable<FundOrderDto> RecentOrders);

[ApiController]
[Route("api/orders")]
public class OrdersController(OrdersDbContext db, OrderSagaOrchestrator saga) : ControllerBase
{
    // ---------- Customer ----------

    [HttpGet("me"), Authorize(Policies.Customer)]
    public async Task<IEnumerable<FundOrderDto>> Mine()
    {
        var customerId = User.CustomerId();
        var list = await Orders().Where(o => o.CustomerId == customerId).OrderByDescending(o => o.Id).Take(200).ToListAsync();
        var sagas = await SagaStates(list);
        return list.Select(o => ToDto(o, null, sagas.GetValueOrDefault(o.Id)));
    }

    [HttpGet("me/portfolio"), Authorize(Policies.Customer)]
    public async Task<PortfolioDto> Portfolio()
    {
        var customerId = (await Trader()).Id;
        var holdings = await db.Holdings.Include(h => h.Fund).Where(h => h.CustomerId == customerId && h.Units > 0).ToListAsync();
        var rows = holdings.Select(h => new HoldingDto(h.FundId, h.Fund.Code, h.Fund.Name, h.Units, h.Fund.Nav, h.Fund.NavDate,
            Math.Round(h.Units * h.Fund.Nav, 2))).OrderByDescending(h => h.MarketValue).ToList();
        var recent = await Orders().Where(o => o.CustomerId == customerId).OrderByDescending(o => o.Id).Take(5).ToListAsync();
        var sagas = await SagaStates(recent);
        return new PortfolioDto("SAR", rows.Sum(h => h.MarketValue), rows, recent.Select(o => ToDto(o, null, sagas.GetValueOrDefault(o.Id))));
    }

    /// <summary>
    /// Places an order and starts its saga. Buy: the orchestrator asks the Cash service to check the balance and
    /// reserve the amount (AwaitingCash → Pending, or Rejected). Sell: units are checked here. APX sync executes
    /// Pending orders at the next NAV; the saga then debits (buy) or credits (sell) the cash.
    /// </summary>
    [HttpPost("me"), Authorize(Policies.Customer)]
    public async Task<FundOrderDto> Place(PlaceOrderRequest req)
    {
        var customer = await Trader();
        var fund = await db.Funds.FindAsync(req.FundId);
        if (fund is null || !fund.IsActive) throw new BusinessRuleException("This fund is not available.");

        var order = new FundOrder { CustomerId = customer.Id, Fund = fund, FundId = fund.Id, Side = req.Side };
        if (req.Side == OrderSide.Buy)
        {
            var amount = req.Amount ?? throw new BusinessRuleException("Enter the amount to invest.");
            if (amount < fund.MinInvestment) throw new BusinessRuleException($"Minimum investment for {fund.Code} is {fund.MinInvestment:N2} {fund.Currency}.");
            order.Amount = Math.Round(amount, 2);
            order.Status = FundOrderStatus.AwaitingCash;
        }
        else
        {
            var units = req.Units ?? throw new BusinessRuleException("Enter the number of units to sell.");
            var held = await db.Holdings.Where(h => h.CustomerId == customer.Id && h.FundId == fund.Id).Select(h => h.Units).FirstOrDefaultAsync();
            var pendingSells = await db.FundOrders
                .Where(o => o.CustomerId == customer.Id && o.FundId == fund.Id && o.Side == OrderSide.Sell && o.Status == FundOrderStatus.Pending)
                .SumAsync(o => o.Units ?? 0);
            if (units > held - pendingSells) throw new BusinessRuleException($"You can sell at most {held - pendingSells:N4} units of {fund.Code}.");
            order.Units = Math.Round(units, 4);
            order.Status = FundOrderStatus.Pending;
        }

        // The saga needs the generated order id: order, saga and its first command commit in one transaction.
        OrderSaga? started = null;
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var tx = await db.Database.BeginTransactionAsync();
            if (order.Id == 0) db.FundOrders.Add(order);
            await db.SaveChangesAsync();
            started = saga.Start(order);
            await db.SaveChangesAsync();
            await tx.CommitAsync();
        });
        return ToDto(order, null, started?.State);
    }

    [HttpPost("me/{id:int}/cancel"), Authorize(Policies.Customer)]
    public async Task<ActionResult<FundOrderDto>> Cancel(int id)
    {
        var customerId = User.CustomerId();
        var order = await Orders().FirstOrDefaultAsync(o => o.Id == id && o.CustomerId == customerId);
        if (order is null) return NotFound();
        if (order.Status is not (FundOrderStatus.Pending or FundOrderStatus.AwaitingCash))
            throw new BusinessRuleException("Only pending orders can be cancelled.");
        order.Status = FundOrderStatus.Cancelled;
        await saga.CancelAsync(order);   // buy: releases the cash hold (compensation)
        await saga.PublishOutcomesAsync();
        await db.SaveChangesAsync();
        return ToDto(order, null, await SagaState(order.Id));
    }

    // ---------- Back office ----------

    [HttpGet("admin/orders"), Authorize(Policies.BackOffice)]
    public async Task<IEnumerable<FundOrderDto>> All([FromQuery] FundOrderStatus? status, [FromQuery] string? search)
    {
        var q = Orders().Include(o => o.Customer).AsQueryable();
        if (status is not null) q = q.Where(o => o.Status == status);
        if (!string.IsNullOrWhiteSpace(search))
            q = q.Where(o => o.Customer.FullName.Contains(search) || o.Fund.Code.Contains(search) || o.Fund.Name.Contains(search));
        var list = await q.OrderByDescending(o => o.Id).Take(300).ToListAsync();
        var sagas = await SagaStates(list);
        return list.Select(o => ToDto(o, o.Customer.FullName, sagas.GetValueOrDefault(o.Id)));
    }

    private IQueryable<FundOrder> Orders() => db.FundOrders.Include(o => o.Fund);

    private async Task<Customer> Trader() =>
        await db.Customers.FindAsync(User.CustomerId())
        ?? throw new BusinessRuleException("You can trade once your KYC is approved.");

    private async Task<OrderSagaState?> SagaState(int orderId) =>
        await db.OrderSagas.Where(s => s.OrderId == orderId).Select(s => (OrderSagaState?)s.State).FirstOrDefaultAsync();

    internal static async Task<Dictionary<int, OrderSagaState?>> SagaStates(OrdersDbContext db, IEnumerable<FundOrder> orders)
    {
        var ids = orders.Select(o => o.Id).ToList();
        return await db.OrderSagas.Where(s => ids.Contains(s.OrderId)).ToDictionaryAsync(s => s.OrderId, s => (OrderSagaState?)s.State);
    }

    private Task<Dictionary<int, OrderSagaState?>> SagaStates(IEnumerable<FundOrder> orders) => SagaStates(db, orders);

    internal static FundOrderDto ToDto(FundOrder o, string? customerName, OrderSagaState? saga) => new(
        o.Id, o.OrderNumber, o.CustomerId, customerName, o.FundId, o.Fund.Code, o.Fund.Name, o.Side, o.Amount, o.Units, o.Nav,
        o.Status, o.StatusReason, o.CreatedAt, o.ExecutedAt, saga);
}
