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

/// <summary>Cash is reserved: the buy order becomes Pending (executable by APX sync).</summary>
public class CashReservedHandler(OrdersDbContext db) : IEventHandler<CashReserved>
{
    public async Task HandleAsync(CashReserved e, CancellationToken ct)
    {
        var order = await db.FundOrders.FindAsync([e.OrderId], ct);
        if (order is { Status: FundOrderStatus.AwaitingCash }) order.Status = FundOrderStatus.Pending;
        // Already cancelled: the cancellation event releases the reservation in the Cash service.
    }
}

public class CashReservationFailedHandler(OrdersDbContext db) : IEventHandler<CashReservationFailed>
{
    public async Task HandleAsync(CashReservationFailed e, CancellationToken ct)
    {
        var order = await db.FundOrders.FindAsync([e.OrderId], ct);
        if (order is not { Status: FundOrderStatus.AwaitingCash }) return;
        order.Status = FundOrderStatus.Rejected;
        order.StatusReason = e.Reason;
    }
}
