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
    public Task HandleAsync(CashReserved e, CancellationToken ct) => saga.OnReservedAsync(e, ct);
}

public class CashReservationFailedHandler(OrderSagaOrchestrator saga) : IEventHandler<CashReservationFailed>
{
    public Task HandleAsync(CashReservationFailed e, CancellationToken ct) => saga.OnReservationFailedAsync(e, ct);
}

public class CashCapturedHandler(OrderSagaOrchestrator saga) : IEventHandler<CashCaptured>
{
    public Task HandleAsync(CashCaptured e, CancellationToken ct) => saga.OnCapturedAsync(e, ct);
}

public class CashCaptureFailedHandler(OrderSagaOrchestrator saga) : IEventHandler<CashCaptureFailed>
{
    public Task HandleAsync(CashCaptureFailed e, CancellationToken ct) => saga.OnCaptureFailedAsync(e, ct);
}

public class CashReleasedHandler(OrderSagaOrchestrator saga) : IEventHandler<CashReleased>
{
    public Task HandleAsync(CashReleased e, CancellationToken ct) => saga.OnReleasedAsync(e, ct);
}

public class CashCreditedHandler(OrderSagaOrchestrator saga) : IEventHandler<CashCredited>
{
    public Task HandleAsync(CashCredited e, CancellationToken ct) => saga.OnCreditedAsync(e, ct);
}

public class CashCreditFailedHandler(OrderSagaOrchestrator saga) : IEventHandler<CashCreditFailed>
{
    public Task HandleAsync(CashCreditFailed e, CancellationToken ct) => saga.OnCreditFailedAsync(e, ct);
}
