using Microsoft.EntityFrameworkCore;
using Oms.Core.Cash;
using Oms.Core.Domain;
using Oms.Core.Messaging;

namespace Oms.Cash.Api;

/// <summary>Opens the customer's cash account when KYC is approved.</summary>
public class KycStatusChangedHandler(CashDbContext db) : IEventHandler<KycStatusChanged>
{
    public async Task HandleAsync(KycStatusChanged e, CancellationToken ct)
    {
        if (e.Status != KycStatus.Approved) return;
        var account = await db.CashAccounts.FirstOrDefaultAsync(a => a.CustomerId == e.CustomerId, ct);
        if (account is null) db.CashAccounts.Add(new CashAccount { CustomerId = e.CustomerId, CustomerName = e.FullName });
        else account.CustomerName = e.FullName;
    }
}

/// <summary>Reserves cash for a buy order, or tells Orders why it can't.</summary>
public class OrderPlacedHandler(CashDbContext db, IEventPublisher events) : IEventHandler<OrderPlaced>
{
    public async Task HandleAsync(OrderPlaced e, CancellationToken ct)
    {
        // A cancellation that overtook this event leaves a Cancelled record: nothing to reserve.
        if (await db.Reservations.AnyAsync(r => r.OrderId == e.OrderId, ct)) return;

        var account = await db.CashAccounts.FirstOrDefaultAsync(a => a.CustomerId == e.CustomerId, ct);
        if (account is null) { events.Publish(new CashReservationFailed(e.OrderId, "No cash account (KYC not approved).")); return; }
        if (e.Amount > account.Available)
        {
            events.Publish(new CashReservationFailed(e.OrderId, $"Insufficient available cash ({account.Available:N2} {account.Currency})."));
            return;
        }
        account.Reserved += e.Amount;
        db.Reservations.Add(new CashReservation
        {
            OrderId = e.OrderId, OrderNumber = e.OrderNumber, CustomerId = e.CustomerId, CashAccountId = account.Id,
            Amount = e.Amount, Status = ReservationStatus.Active,
        });
        events.Publish(new CashReserved(e.OrderId));
    }
}

/// <summary>Releases the reservation of a cancelled buy order.</summary>
public class OrderCancelledHandler(CashDbContext db) : IEventHandler<OrderCancelled>
{
    public async Task HandleAsync(OrderCancelled e, CancellationToken ct)
    {
        if (e.Side != OrderSide.Buy) return;
        var reservation = await db.Reservations.FirstOrDefaultAsync(r => r.OrderId == e.OrderId, ct);
        if (reservation is null)
        {
            db.Reservations.Add(new CashReservation
            {
                OrderId = e.OrderId, OrderNumber = e.OrderNumber, CustomerId = e.CustomerId,
                Status = ReservationStatus.Cancelled, ClosedAt = DateTime.UtcNow,
            });
            return;
        }
        if (reservation.Status != ReservationStatus.Active) return;
        var account = await db.CashAccounts.FirstAsync(a => a.Id == reservation.CashAccountId, ct);
        account.Reserved -= reservation.Amount;
        reservation.Status = ReservationStatus.Released;
        reservation.ClosedAt = DateTime.UtcNow;
    }
}

/// <summary>Settles an executed order: buy debits the reserved cash, sell credits the proceeds.</summary>
public class OrderExecutedHandler(CashDbContext db) : IEventHandler<OrderExecuted>
{
    public async Task HandleAsync(OrderExecuted e, CancellationToken ct)
    {
        var account = await db.CashAccounts.FirstAsync(a => a.CustomerId == e.CustomerId, ct);
        var now = DateTime.UtcNow;
        if (e.Side == OrderSide.Buy)
        {
            var reservation = await db.Reservations.FirstOrDefaultAsync(r => r.OrderId == e.OrderId, ct);
            if (reservation is { Status: ReservationStatus.Active })
            {
                account.Reserved -= reservation.Amount;
                reservation.Status = ReservationStatus.Consumed;
                reservation.ClosedAt = now;
            }
            CashLedger.Post(account, CashTransactionType.OrderBuy, -e.Amount, e.OrderNumber, now);
        }
        else
        {
            CashLedger.Post(account, CashTransactionType.OrderSell, e.Amount, e.OrderNumber, now);
        }
    }
}
