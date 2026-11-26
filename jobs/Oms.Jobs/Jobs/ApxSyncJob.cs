using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Oms.Core.Domain;
using Oms.Core.Orders;

namespace Oms.Jobs;

/// <summary>
/// APX sync job (Orders database). In production it would pull official NAVs from Advent APX and post executed trades
/// back. Here it moves each fund's NAV by up to ±1% (the "APX price feed") and executes all Pending orders at that NAV.
/// For each execution the order saga sends the cash step to the Cash service: CaptureCash (buy) or CreditCash (sell).
/// </summary>
public class ApxSyncJob(OrdersDbContext db, OrderSagaOrchestrator saga, ILogger<ApxSyncJob> logger) : IBatchJob
{
    public const string Name = "apx-sync";

    public async Task<(int, string)> RunAsync(CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var funds = await db.Funds.Where(f => f.IsActive).ToListAsync(ct);
        foreach (var f in funds)
        {
            var move = (decimal)(Random.Shared.NextDouble() * 0.02 - 0.01);
            f.Nav = Math.Max(0.0001m, Math.Round(f.Nav * (1 + move), 4));
            f.NavDate = today;
        }
        await db.SaveChangesAsync(ct);

        var orders = await db.FundOrders.Include(o => o.Fund)
            .Where(o => o.Status == FundOrderStatus.Pending)
            .OrderBy(o => o.Id).Take(1000).ToListAsync(ct);

        int executed = 0, failed = 0;
        foreach (var o in orders)
        {
            var holding = await db.Holdings.FirstOrDefaultAsync(h => h.CustomerId == o.CustomerId && h.FundId == o.FundId, ct);
            if (holding is null)
            {
                holding = new Holding { CustomerId = o.CustomerId, FundId = o.FundId };
                db.Holdings.Add(holding);
            }

            try
            {
                var amount = Trading.Execute(o, holding, DateTime.UtcNow);
                await saga.OnExecutedAsync(o, amount, ct);
                await saga.PublishOutcomesAsync(ct);
                await db.SaveChangesAsync(ct);   // order, holding, saga step and the cash command together
                executed++;
                logger.LogInformation("Executed {Order}: {Side} {Units} units of {Fund} @ {Nav}", o.OrderNumber, o.Side, o.Units, o.Fund.Code, o.Nav);
            }
            catch (BusinessRuleException ex)
            {
                // Execute validates before changing anything, so the order stays pending for operations; carry on.
                failed++;
                if (db.Entry(holding).State == EntityState.Added) db.Entry(holding).State = EntityState.Detached;
                logger.LogWarning("Could not execute {Order}: {Reason}", o.OrderNumber, ex.Message);
            }
        }

        return (executed, $"{funds.Count} NAVs updated, {executed} orders executed, {failed} failed");
    }
}
