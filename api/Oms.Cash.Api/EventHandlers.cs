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

// ---------------------------------------------------------------------------------------------------------------
// Order saga participant. The Orders service orchestrates; Cash executes each command and replies. Every command is
// idempotent per order (CashReservation row): a re-sent command returns the same outcome and never moves money twice.
// ---------------------------------------------------------------------------------------------------------------

/// <summary>Balance check + hold for a buy order.</summary>
public class ReserveCashHandler(CashDbContext db, IEventPublisher events) : IEventHandler<ReserveCash>
{
    public async Task HandleAsync(ReserveCash c, CancellationToken ct)
    {
        var existing = await db.Reservations.FirstOrDefaultAsync(r => r.OrderId == c.OrderId, ct);
        if (existing is not null)
        {
            // Re-sent command (or the release overtook it): answer with the outcome already recorded.
            switch (existing.Status)
            {
                case ReservationStatus.Active or ReservationStatus.Consumed:
                    events.Publish(new CashReserved(c.SagaId, c.OrderId, await Available(existing.CashAccountId, ct))); break;
                case ReservationStatus.Failed:
                    events.Publish(new CashReservationFailed(c.SagaId, c.OrderId, existing.Reason ?? "Reservation failed.")); break;
                default:
                    events.Publish(new CashReservationFailed(c.SagaId, c.OrderId, "The order was cancelled.")); break;
            }
            return;
        }

        var reservation = new CashReservation
        {
            SagaId = c.SagaId, OrderId = c.OrderId, OrderNumber = c.OrderNumber, Side = OrderSide.Buy,
            CustomerId = c.CustomerId, Amount = c.Amount,
        };
        db.Reservations.Add(reservation);

        var account = await db.CashAccounts.FirstOrDefaultAsync(a => a.CustomerId == c.CustomerId, ct);
        var reason = account is null ? "No cash account (KYC not approved)."
            : c.Amount > account.Available ? $"Insufficient available cash ({account.Available:N2} {account.Currency})."
            : null;
        if (reason is not null)
        {
            reservation.Status = ReservationStatus.Failed;
            reservation.Reason = reason;
            reservation.ClosedAt = DateTime.UtcNow;
            events.Publish(new CashReservationFailed(c.SagaId, c.OrderId, reason));
            return;
        }

        account!.Reserved += c.Amount;
        reservation.CashAccountId = account.Id;
        reservation.Status = ReservationStatus.Active;
        events.Publish(new CashReserved(c.SagaId, c.OrderId, account.Available));
    }

    private async Task<decimal> Available(int? accountId, CancellationToken ct) =>
        accountId is null ? 0 : (await db.CashAccounts.FirstAsync(a => a.Id == accountId, ct)).Available;
}

/// <summary>Debit of the held amount once the buy order is executed.</summary>
public class CaptureCashHandler(CashDbContext db, IEventPublisher events) : IEventHandler<CaptureCash>
{
    public async Task HandleAsync(CaptureCash c, CancellationToken ct)
    {
        var reservation = await db.Reservations.FirstOrDefaultAsync(r => r.OrderId == c.OrderId, ct);
        switch (reservation?.Status)
        {
            case ReservationStatus.Consumed:
                var done = await db.CashAccounts.FirstAsync(a => a.Id == reservation.CashAccountId, ct);
                events.Publish(new CashCaptured(c.SagaId, c.OrderId, done.Balance));
                return;
            case ReservationStatus.Active:
                var account = await db.CashAccounts.FirstAsync(a => a.Id == reservation.CashAccountId, ct);
                var now = DateTime.UtcNow;
                account.Reserved -= reservation.Amount;
                CashLedger.Post(account, CashTransactionType.OrderBuy, -c.Amount, c.OrderNumber, now);
                reservation.Status = ReservationStatus.Consumed;
                reservation.ClosedAt = now;
                events.Publish(new CashCaptured(c.SagaId, c.OrderId, account.Balance));
                return;
            default:
                events.Publish(new CashCaptureFailed(c.SagaId, c.OrderId,
                    reservation is null ? "No cash was reserved for this order." : $"The reservation is {reservation.Status.ToString().ToLowerInvariant()}."));
                return;
        }
    }
}

/// <summary>Compensation: release the hold. Always replies, even when there was nothing to release.</summary>
public class ReleaseCashHandler(CashDbContext db, IEventPublisher events) : IEventHandler<ReleaseCash>
{
    public async Task HandleAsync(ReleaseCash c, CancellationToken ct)
    {
        var reservation = await db.Reservations.FirstOrDefaultAsync(r => r.OrderId == c.OrderId, ct);
        if (reservation is null)
        {
            // Release arrived before the reserve command: leave a tombstone so a late ReserveCash is refused.
            db.Reservations.Add(new CashReservation
            {
                SagaId = c.SagaId, OrderId = c.OrderId, OrderNumber = c.OrderNumber, CustomerId = c.CustomerId,
                Status = ReservationStatus.Cancelled, ClosedAt = DateTime.UtcNow,
            });
        }
        else if (reservation.Status == ReservationStatus.Active)
        {
            var account = await db.CashAccounts.FirstAsync(a => a.Id == reservation.CashAccountId, ct);
            account.Reserved -= reservation.Amount;
            reservation.Status = ReservationStatus.Released;
            reservation.ClosedAt = DateTime.UtcNow;
        }
        events.Publish(new CashReleased(c.SagaId, c.OrderId));
    }
}

/// <summary>Credit of the proceeds of an executed sell order.</summary>
public class CreditCashHandler(CashDbContext db, IEventPublisher events) : IEventHandler<CreditCash>
{
    public async Task HandleAsync(CreditCash c, CancellationToken ct)
    {
        var existing = await db.Reservations.FirstOrDefaultAsync(r => r.OrderId == c.OrderId, ct);
        var account = await db.CashAccounts.FirstOrDefaultAsync(a => a.CustomerId == c.CustomerId, ct);
        if (existing is { Status: ReservationStatus.Credited })
        {
            events.Publish(new CashCredited(c.SagaId, c.OrderId, account?.Balance ?? 0));
            return;
        }
        if (account is null)
        {
            events.Publish(new CashCreditFailed(c.SagaId, c.OrderId, "No cash account for this customer."));
            return;
        }
        var now = DateTime.UtcNow;
        CashLedger.Post(account, CashTransactionType.OrderSell, c.Amount, c.OrderNumber, now);
        db.Reservations.Add(new CashReservation
        {
            SagaId = c.SagaId, OrderId = c.OrderId, OrderNumber = c.OrderNumber, Side = OrderSide.Sell,
            CustomerId = c.CustomerId, CashAccountId = account.Id, Amount = c.Amount,
            Status = ReservationStatus.Credited, ClosedAt = now,
        });
        events.Publish(new CashCredited(c.SagaId, c.OrderId, account.Balance));
    }
}
