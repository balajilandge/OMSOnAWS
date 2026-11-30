using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Oms.Core.Domain;
using Oms.Core.Messaging;
using Oms.Core.Tenancy;

namespace Oms.Core.Orders;

/// <summary>
/// States of an order saga. Buy:  ReservingCash → AwaitingExecution → CapturingCash → Completed.
/// Sell: AwaitingExecution → CreditingCash → Completed. Cancel: → ReleasingCash → Cancelled.
/// Failures: Rejected (no funds), Compensated (settlement failed; execution undone, hold released),
/// NeedsAttention (Cash did not answer after the retries; operations must check).
/// </summary>
public enum OrderSagaState
{
    ReservingCash, AwaitingExecution, CapturingCash, CreditingCash, ReleasingCash,
    Completed, Rejected, Cancelled, Compensated, NeedsAttention,
}

/// <summary>The saga log of one fund order: where it is, what it is waiting for and until when.</summary>
public class OrderSaga : ITenantEntity
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string TenantId { get; set; } = "";
    public int OrderId { get; set; }
    public string OrderNumber { get; set; } = "";
    public int CustomerId { get; set; }
    public OrderSide Side { get; set; }
    public decimal? Amount { get; set; }
    public OrderSagaState State { get; set; }
    /// <summary>Where a ReleasingCash step ends: Cancelled, Compensated or Rejected.</summary>
    public OrderSagaState? AfterRelease { get; set; }
    public int Attempts { get; set; }
    public DateTime? DeadlineAt { get; set; }
    public string? LastError { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? CompletedAt { get; set; }
    public List<OrderSagaStep> Steps { get; set; } = [];

    public bool IsFinished => State is OrderSagaState.Completed or OrderSagaState.Rejected or OrderSagaState.Cancelled
        or OrderSagaState.Compensated or OrderSagaState.NeedsAttention;
}

public class OrderSagaStep : ITenantEntity
{
    public long Id { get; set; }
    public string TenantId { get; set; } = "";
    public Guid SagaId { get; set; }
    public DateTime At { get; set; } = DateTime.UtcNow;
    public string Step { get; set; } = "";
    public string? Detail { get; set; }
}

/// <summary>
/// Orchestrates the cash side of a fund order with the Cash service (saga pattern, orchestration style):
/// it sends commands (ReserveCash, CaptureCash, CreditCash, ReleaseCash), reacts to the replies, compensates when a
/// step fails and re-sends a command when its reply is overdue. Every state change and command is saved in the same
/// transaction as the order change (via the outbox), so the saga never loses a step.
/// The caller saves the DbContext.
/// </summary>
public class OrderSagaOrchestrator(OrdersDbContext db, IEventPublisher events, ILogger<OrderSagaOrchestrator> log)
{
    public static readonly TimeSpan ReplyTimeout = TimeSpan.FromMinutes(2);
    public const int MaxResends = 3;

    // ------------------------------------------------------------------ started by the Orders API / APX job

    /// <summary>A new order (its id must already be assigned). Buy: reserve cash. Sell: wait for execution.</summary>
    public OrderSaga Start(FundOrder order)
    {
        var saga = new OrderSaga
        {
            OrderId = order.Id, OrderNumber = order.OrderNumber, CustomerId = order.CustomerId, Side = order.Side, Amount = order.Amount,
        };
        db.OrderSagas.Add(saga);
        Step(saga, "Started", $"{order.Side} order {order.OrderNumber}");
        if (order.Side == OrderSide.Buy) Send(saga, OrderSagaState.ReservingCash, new ReserveCash(saga.Id, order.Id, order.OrderNumber, order.CustomerId, order.Amount!.Value));
        else Move(saga, OrderSagaState.AwaitingExecution, "Units checked; waiting for APX execution");
        return saga;
    }

    /// <summary>An order placed before sagas existed: track it from execution on (its cash was handled the old way).</summary>
    private OrderSaga Adopt(FundOrder order)
    {
        var saga = new OrderSaga
        {
            OrderId = order.Id, OrderNumber = order.OrderNumber, CustomerId = order.CustomerId, Side = order.Side,
            Amount = order.Amount, State = OrderSagaState.AwaitingExecution,
        };
        db.OrderSagas.Add(saga);
        Step(saga, "Adopted", "Order placed before sagas were introduced");
        return saga;
    }

    /// <summary>Customer cancels an order that has not been executed.</summary>
    public async Task CancelAsync(FundOrder order, CancellationToken ct = default)
    {
        var saga = await ForOrder(order.Id, ct);
        if (saga is null) return;
        if (saga.Side == OrderSide.Buy && saga.State is OrderSagaState.ReservingCash or OrderSagaState.AwaitingExecution)
        {
            saga.AfterRelease = OrderSagaState.Cancelled;
            Send(saga, OrderSagaState.ReleasingCash, new ReleaseCash(saga.Id, saga.OrderId, saga.OrderNumber, saga.CustomerId), "Cancelled by customer");
        }
        else Finish(saga, OrderSagaState.Cancelled, "Cancelled by customer");
    }

    /// <summary>APX sync executed the order at <paramref name="amount"/>: debit (buy) or credit (sell) the cash.</summary>
    public async Task OnExecutedAsync(FundOrder order, decimal amount, CancellationToken ct = default)
    {
        var saga = await ForOrder(order.Id, ct) ?? Adopt(order);
        saga.Amount = amount;
        Step(saga, "Executed", $"{order.Units:N4} units @ {order.Nav:N4}, amount {amount:N2}");
        if (order.Side == OrderSide.Buy)
            Send(saga, OrderSagaState.CapturingCash, new CaptureCash(saga.Id, order.Id, order.OrderNumber, order.CustomerId, amount));
        else
            Send(saga, OrderSagaState.CreditingCash, new CreditCash(saga.Id, order.Id, order.OrderNumber, order.CustomerId, amount));
    }

    // ------------------------------------------------------------------ replies from the Cash service

    public async Task OnReservedAsync(CashReserved r, CancellationToken ct)
    {
        if (await Expect(r.SagaId, OrderSagaState.ReservingCash, nameof(CashReserved), ct) is not { } saga) return;
        var order = await Order(saga, ct);
        if (order.Status == FundOrderStatus.AwaitingCash) order.Status = FundOrderStatus.Pending;
        Move(saga, OrderSagaState.AwaitingExecution, $"Cash reserved (available after hold {r.Available:N2})");
    }

    public async Task OnReservationFailedAsync(CashReservationFailed r, CancellationToken ct)
    {
        if (await Expect(r.SagaId, OrderSagaState.ReservingCash, nameof(CashReservationFailed), ct) is not { } saga) return;
        var order = await Order(saga, ct);
        order.Status = FundOrderStatus.Rejected;
        order.StatusReason = r.Reason;
        Finish(saga, OrderSagaState.Rejected, r.Reason);
    }

    public async Task OnCapturedAsync(CashCaptured r, CancellationToken ct)
    {
        if (await Expect(r.SagaId, OrderSagaState.CapturingCash, nameof(CashCaptured), ct) is not { } saga) return;
        Finish(saga, OrderSagaState.Completed, $"Cash debited (balance {r.BalanceAfter:N2})");
    }

    /// <summary>Compensation: undo the execution (holding), fail the order and release any hold.</summary>
    public async Task OnCaptureFailedAsync(CashCaptureFailed r, CancellationToken ct)
    {
        if (await Expect(r.SagaId, OrderSagaState.CapturingCash, nameof(CashCaptureFailed), ct) is not { } saga) return;
        var order = await Order(saga, ct);
        await UndoExecution(order, ct);
        order.Status = FundOrderStatus.Failed;
        order.StatusReason = $"Settlement failed: {r.Reason}";
        saga.LastError = r.Reason;
        saga.AfterRelease = OrderSagaState.Compensated;
        Send(saga, OrderSagaState.ReleasingCash, new ReleaseCash(saga.Id, saga.OrderId, saga.OrderNumber, saga.CustomerId),
            $"Debit failed ({r.Reason}); execution undone, releasing hold");
    }

    public async Task OnCreditedAsync(CashCredited r, CancellationToken ct)
    {
        if (await Expect(r.SagaId, OrderSagaState.CreditingCash, nameof(CashCredited), ct) is not { } saga) return;
        Finish(saga, OrderSagaState.Completed, $"Proceeds credited (balance {r.BalanceAfter:N2})");
    }

    /// <summary>Compensation: give the units back and fail the order.</summary>
    public async Task OnCreditFailedAsync(CashCreditFailed r, CancellationToken ct)
    {
        if (await Expect(r.SagaId, OrderSagaState.CreditingCash, nameof(CashCreditFailed), ct) is not { } saga) return;
        var order = await Order(saga, ct);
        await UndoExecution(order, ct);
        order.Status = FundOrderStatus.Failed;
        order.StatusReason = $"Settlement failed: {r.Reason}";
        saga.LastError = r.Reason;
        Finish(saga, OrderSagaState.Compensated, $"Credit failed ({r.Reason}); units returned");
    }

    public async Task OnReleasedAsync(CashReleased r, CancellationToken ct)
    {
        if (await Expect(r.SagaId, OrderSagaState.ReleasingCash, nameof(CashReleased), ct) is not { } saga) return;
        Finish(saga, saga.AfterRelease ?? OrderSagaState.Cancelled, "Cash hold released");
    }

    // ------------------------------------------------------------------ timeouts

    /// <summary>Re-sends the pending command of every overdue saga (Cash handles it idempotently); gives up after <see cref="MaxResends"/>.</summary>
    public async Task<int> CheckTimeoutsAsync(CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;
        var overdue = await db.OrderSagas.Where(s => s.DeadlineAt != null && s.DeadlineAt < now).Take(200).ToListAsync(ct);
        foreach (var saga in overdue)
        {
            if (saga.IsFinished) { saga.DeadlineAt = null; continue; }
            if (saga.Attempts >= MaxResends)
            {
                await GiveUp(saga, ct);
                continue;
            }
            saga.Attempts++;
            IntegrationEvent command = saga.State switch
            {
                OrderSagaState.ReservingCash => new ReserveCash(saga.Id, saga.OrderId, saga.OrderNumber, saga.CustomerId, saga.Amount!.Value),
                OrderSagaState.CapturingCash => new CaptureCash(saga.Id, saga.OrderId, saga.OrderNumber, saga.CustomerId, saga.Amount!.Value),
                OrderSagaState.CreditingCash => new CreditCash(saga.Id, saga.OrderId, saga.OrderNumber, saga.CustomerId, saga.Amount!.Value),
                _ => new ReleaseCash(saga.Id, saga.OrderId, saga.OrderNumber, saga.CustomerId),
            };
            events.Publish(command);
            saga.DeadlineAt = now + ReplyTimeout;
            saga.UpdatedAt = now;
            Step(saga, "Timeout", $"No reply from Cash; re-sent {command.GetType().Name} (attempt {saga.Attempts + 1})");
        }
        return overdue.Count;
    }

    private async Task GiveUp(OrderSaga saga, CancellationToken ct)
    {
        var order = await Order(saga, ct);
        if (saga.State == OrderSagaState.ReservingCash)
        {
            // Never heard back: reject the order and release, in case the hold was placed but the reply was lost.
            order.Status = FundOrderStatus.Rejected;
            order.StatusReason = "The cash service did not respond. Please try again.";
            saga.AfterRelease = OrderSagaState.Rejected;
            saga.Attempts = 0;
            Send(saga, OrderSagaState.ReleasingCash, new ReleaseCash(saga.Id, saga.OrderId, saga.OrderNumber, saga.CustomerId),
                "No reply to ReserveCash; order rejected, releasing any hold");
            return;
        }
        saga.LastError = $"No reply while {saga.State}";
        Finish(saga, OrderSagaState.NeedsAttention, $"No reply from Cash after {MaxResends + 1} attempts while {saga.State}; needs operations");
        log.LogError("Order saga {Saga} for {Order} needs attention: no reply while {State}", saga.Id, saga.OrderNumber, saga.State);
    }

    // ------------------------------------------------------------------ helpers

    private void Send(OrderSaga saga, OrderSagaState state, IntegrationEvent command, string? why = null)
    {
        events.Publish(command);
        saga.State = state;
        saga.Attempts = 0;
        saga.DeadlineAt = DateTime.UtcNow + ReplyTimeout;
        saga.UpdatedAt = DateTime.UtcNow;
        Step(saga, state.ToString(), why is null ? $"Sent {command.GetType().Name}" : $"{why}; sent {command.GetType().Name}");
    }

    private void Move(OrderSaga saga, OrderSagaState state, string detail)
    {
        saga.State = state;
        saga.DeadlineAt = null;
        saga.UpdatedAt = DateTime.UtcNow;
        Step(saga, state.ToString(), detail);
    }

    private void Finish(OrderSaga saga, OrderSagaState state, string detail)
    {
        Move(saga, state, detail);
        saga.CompletedAt = DateTime.UtcNow;
        var outcome = state switch
        {
            OrderSagaState.Completed => "Confirmed",
            OrderSagaState.Rejected => "Rejected",
            OrderSagaState.Compensated => "Failed",
            _ => null,   // Cancelled (customer's own action) and NeedsAttention (operations) send no SMS
        };
        if (outcome is not null) pendingOutcomes.Add((saga, outcome));
    }

    private readonly List<(OrderSaga Saga, string Outcome)> pendingOutcomes = [];

    /// <summary>
    /// Publishes OrderOutcome for sagas that finished in this unit of work (the customer gets an SMS). Called by the
    /// handlers/job before saving, so the event commits with the saga change.
    /// </summary>
    public async Task PublishOutcomesAsync(CancellationToken ct = default)
    {
        foreach (var (saga, outcome) in pendingOutcomes)
        {
            var order = await Order(saga, ct);
            events.Publish(new OrderOutcome(order.Id, order.OrderNumber, order.CustomerId, order.Side, order.Fund.Code, order.Fund.Name,
                order.Units, order.Nav, order.Amount, outcome, order.StatusReason));
            Step(saga, "Notified", $"Order {outcome.ToLowerInvariant()} SMS requested");
        }
        pendingOutcomes.Clear();
    }

    private void Step(OrderSaga saga, string step, string? detail)
    {
        System.Diagnostics.Activity.Current?.SetTag("oms.order", saga.OrderNumber);
        System.Diagnostics.Activity.Current?.AddEvent(new System.Diagnostics.ActivityEvent($"saga {step}"));
        AddStep(saga, step, detail);
    }

    private void AddStep(OrderSaga saga, string step, string? detail) =>
        saga.Steps.Add(new OrderSagaStep { TenantId = saga.TenantId, SagaId = saga.Id, Step = step, Detail = detail?.Length > 500 ? detail[..500] : detail });

    /// <summary>The saga if it is in <paramref name="state"/>; otherwise a late or duplicate reply, which is logged and ignored.</summary>
    private async Task<OrderSaga?> Expect(Guid sagaId, OrderSagaState state, string reply, CancellationToken ct)
    {
        var saga = await db.OrderSagas.FirstOrDefaultAsync(s => s.Id == sagaId, ct);
        if (saga is null) { log.LogWarning("{Reply} for unknown saga {Saga}", reply, sagaId); return null; }
        if (saga.State != state)
        {
            Step(saga, "Ignored", $"{reply} arrived while {saga.State}");
            return null;
        }
        return saga;
    }

    private Task<OrderSaga?> ForOrder(int orderId, CancellationToken ct) => db.OrderSagas.FirstOrDefaultAsync(s => s.OrderId == orderId, ct);

    private async Task<FundOrder> Order(OrderSaga saga, CancellationToken ct) =>
        await db.FundOrders.Include(o => o.Fund).FirstAsync(o => o.Id == saga.OrderId, ct);

    private async Task UndoExecution(FundOrder order, CancellationToken ct)
    {
        if (order.Status != FundOrderStatus.Executed || order.Units is null) return;
        var holding = await db.Holdings.FirstAsync(h => h.CustomerId == order.CustomerId && h.FundId == order.FundId, ct);
        holding.Units += order.Side == OrderSide.Buy ? -order.Units.Value : order.Units.Value;
    }
}

/// <summary>Periodic saga timeout check for every tenant (run by the outbox sweep: every 5 s locally, every 5 min on AWS).</summary>
public class OrderSagaTimeoutTask(IServiceProvider services, ILogger<OrderSagaTimeoutTask> log) : IPeriodicTask
{
    public async Task RunAsync(CancellationToken ct)
    {
        foreach (var tenant in Tenants.All)
        {
            await using var scope = services.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<TenantContext>().Set(tenant.Code);
            var count = await scope.ServiceProvider.GetRequiredService<OrderSagaOrchestrator>().CheckTimeoutsAsync(ct);
            if (count > 0)
            {
                await scope.ServiceProvider.GetRequiredService<OrderSagaOrchestrator>().PublishOutcomesAsync(ct);
                await scope.ServiceProvider.GetRequiredService<OrdersDbContext>().SaveChangesAsync(ct);
                await scope.ServiceProvider.GetRequiredService<IOutboxFlusher>().DispatchAsync(ct: ct);
                log.LogWarning("{Count} overdue order saga(s) handled for {Tenant}", count, tenant.Code);
            }
        }
    }
}

/// <summary>
/// Removes finished sagas (and, through the database cascade, their step logs) older than Retention:SagaDays (default 90).
/// Sagas that NeedAttention are never removed. Runs at most once an hour per process, in small batches.
/// </summary>
public sealed class OrderSagaRetentionTask(IServiceProvider services, IConfiguration config, ILogger<OrderSagaRetentionTask> log) : IPeriodicTask
{
    private static DateTime lastRun = DateTime.MinValue;

    public async Task RunAsync(CancellationToken ct)
    {
        if (DateTime.UtcNow - lastRun < TimeSpan.FromHours(1)) return;
        lastRun = DateTime.UtcNow;

        var days = Math.Max(config.GetValue("Retention:SagaDays", 90), 30);
        var cutoff = DateTime.UtcNow.AddDays(-days);
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OrdersDbContext>();
        var removed = 0;
        for (var i = 0; i < 10; i++)
        {
            var ids = await db.OrderSagas.IgnoreQueryFilters()
                .Where(s => (s.State == OrderSagaState.Completed || s.State == OrderSagaState.Rejected || s.State == OrderSagaState.Cancelled
                             || s.State == OrderSagaState.Compensated) && (s.CompletedAt ?? s.UpdatedAt) < cutoff)
                .Select(s => s.Id).Take(500).ToListAsync(ct);
            if (ids.Count == 0) break;
            removed += await db.OrderSagas.IgnoreQueryFilters().Where(s => ids.Contains(s.Id)).ExecuteDeleteAsync(ct);
            if (ids.Count < 500) break;
        }
        if (removed > 0) log.LogInformation("Retention: removed {Count} finished order saga(s) older than {Days} days", removed, days);
    }
}
