using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Oms.Core.Cash;
using Oms.Core.Domain;

namespace Oms.Jobs;

/// <summary>
/// ANB cash deposit job (Cash database). In production this would read ANB's incoming-transfer statement; here the
/// "bank" confirms each pending deposit notification. A bank reference starting with REJECT simulates an unmatched transfer.
/// </summary>
public class AnbCashDepositJob(CashDbContext db, ILogger<AnbCashDepositJob> logger) : IBatchJob
{
    public const string Name = "anb-cash-deposit";

    public async Task<(int, string)> RunAsync(CancellationToken ct)
    {
        var pending = await db.CashRequests.Include(r => r.CashAccount)
            .Where(r => r.Type == CashRequestType.Deposit && r.Status == CashRequestStatus.Pending)
            .OrderBy(r => r.Id).Take(500).ToListAsync(ct);

        int credited = 0, rejected = 0;
        foreach (var r in pending)
        {
            var now = DateTime.UtcNow;
            r.ProcessedAt = now;
            if (r.BankReference?.StartsWith("REJECT", StringComparison.OrdinalIgnoreCase) == true)
            {
                r.Status = CashRequestStatus.Rejected;
                r.Notes = "No matching transfer found in the ANB statement.";
                rejected++;
                continue;
            }
            CashLedger.Post(r.CashAccount, CashTransactionType.Deposit, r.Amount, $"ANB {r.BankReference}", now);
            r.Status = CashRequestStatus.Completed;
            r.Notes = "Matched to ANB statement.";
            credited++;
            logger.LogInformation("Credited deposit {Id}: {Amount} to {Account}", r.Id, r.Amount, r.CashAccount.AccountNumber);
        }

        await db.SaveChangesAsync(ct);
        return (pending.Count, $"{credited} credited, {rejected} rejected");
    }
}

/// <summary>ANB withdrawals job (Cash database): "sends" each pending withdrawal to ANB and debits the reserved cash.</summary>
public class AnbWithdrawalsJob(CashDbContext db, ILogger<AnbWithdrawalsJob> logger) : IBatchJob
{
    public const string Name = "anb-withdrawals";

    public async Task<(int, string)> RunAsync(CancellationToken ct)
    {
        var pending = await db.CashRequests.Include(r => r.CashAccount)
            .Where(r => r.Type == CashRequestType.Withdrawal && r.Status == CashRequestStatus.Pending)
            .OrderBy(r => r.Id).Take(500).ToListAsync(ct);

        decimal total = 0;
        foreach (var r in pending)
        {
            var now = DateTime.UtcNow;
            var bankRef = $"ANBW{now:yyMMddHHmmss}{r.Id:D5}";
            r.CashAccount.Reserved -= r.Amount;
            CashLedger.Post(r.CashAccount, CashTransactionType.Withdrawal, -r.Amount, bankRef, now);
            r.Status = CashRequestStatus.Completed;
            r.BankReference = bankRef;
            r.Notes = $"Paid to {r.Iban}.";
            r.ProcessedAt = now;
            total += r.Amount;
            logger.LogInformation("Paid withdrawal {Id}: {Amount} to {Iban}", r.Id, r.Amount, r.Iban);
        }

        await db.SaveChangesAsync(ct);
        return (pending.Count, $"{pending.Count} paid, total {total:N2}");
    }
}
