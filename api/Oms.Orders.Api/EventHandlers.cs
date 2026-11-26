using Oms.Core.Domain;
using Oms.Core.Messaging;
using Oms.Core.Orders;

namespace Oms.Orders.Api;

/// <summary>An approved customer may trade.</summary>
public class KycStatusChangedHandler(OrdersDbContext db) : IEventHandler<KycStatusChanged>
{
    public async Task HandleAsync(KycStatusChanged e, CancellationToken ct)
    {
        if (e.Status != KycStatus.Approved) return;
        var customer = await db.Customers.FindAsync([e.CustomerId], ct);
        if (customer is null) db.Customers.Add(new Customer { Id = e.CustomerId, FullName = e.FullName });
        else customer.FullName = e.FullName;
    }
}

// Replies from the Cash service to the order saga orchestrator (handled once each; the consumer saves).
public class CashReservedHandler(OrderSagaOrchestrator saga) : IEventHandler<CashReserved>
{
    public async Task HandleAsync(CashReserved e, CancellationToken ct) { await saga.OnReservedAsync(e, ct); await saga.PublishOutcomesAsync(ct); }
}

public class CashReservationFailedHandler(OrderSagaOrchestrator saga) : IEventHandler<CashReservationFailed>
{
    public async Task HandleAsync(CashReservationFailed e, CancellationToken ct) { await saga.OnReservationFailedAsync(e, ct); await saga.PublishOutcomesAsync(ct); }
}

public class CashCapturedHandler(OrderSagaOrchestrator saga) : IEventHandler<CashCaptured>
{
    public async Task HandleAsync(CashCaptured e, CancellationToken ct) { await saga.OnCapturedAsync(e, ct); await saga.PublishOutcomesAsync(ct); }
}

public class CashCaptureFailedHandler(OrderSagaOrchestrator saga) : IEventHandler<CashCaptureFailed>
{
    public async Task HandleAsync(CashCaptureFailed e, CancellationToken ct) { await saga.OnCaptureFailedAsync(e, ct); await saga.PublishOutcomesAsync(ct); }
}

public class CashReleasedHandler(OrderSagaOrchestrator saga) : IEventHandler<CashReleased>
{
    public async Task HandleAsync(CashReleased e, CancellationToken ct) { await saga.OnReleasedAsync(e, ct); await saga.PublishOutcomesAsync(ct); }
}

public class CashCreditedHandler(OrderSagaOrchestrator saga) : IEventHandler<CashCredited>
{
    public async Task HandleAsync(CashCredited e, CancellationToken ct) { await saga.OnCreditedAsync(e, ct); await saga.PublishOutcomesAsync(ct); }
}

public class CashCreditFailedHandler(OrderSagaOrchestrator saga) : IEventHandler<CashCreditFailed>
{
    public async Task HandleAsync(CashCreditFailed e, CancellationToken ct) { await saga.OnCreditFailedAsync(e, ct); await saga.PublishOutcomesAsync(ct); }
}
