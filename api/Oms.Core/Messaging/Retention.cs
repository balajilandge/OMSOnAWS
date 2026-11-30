using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Oms.Core.Data;

namespace Oms.Core.Messaging;

/// <summary>
/// Housekeeping so the databases do not grow without bound: deletes outbox rows that were sent and inbox rows (processed
/// messages) older than the retention period. Settings: Retention:MessageDays (default 30). The inbox must be kept longer than a
/// message can still be redelivered (SQS dead-letter queues keep 14 days), so 30 days is safe. Unsent or failed outbox rows
/// are never deleted. Runs at most once an hour per process, in small batches, on the outbox-sweep cadence.
/// </summary>
public sealed class MessageRetentionTask<TContext>(IServiceProvider services, IConfiguration config, ILogger<MessageRetentionTask<TContext>> log)
    : IPeriodicTask where TContext : OmsDbContextBase
{
    private const int Batch = 2000;
    private const int MaxBatchesPerRun = 10;
    private static DateTime lastRun = DateTime.MinValue;

    public async Task RunAsync(CancellationToken ct)
    {
        if (DateTime.UtcNow - lastRun < TimeSpan.FromHours(1)) return;
        lastRun = DateTime.UtcNow;

        var days = Math.Max(config.GetValue("Retention:MessageDays", 30), 15);   // never below the DLQ retention
        var cutoff = DateTime.UtcNow.AddDays(-days);
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TContext>();

        var outbox = 0;
        var inbox = 0;
        for (var i = 0; i < MaxBatchesPerRun; i++)
        {
            var ids = await db.Outbox.Where(m => m.SentAt != null && m.SentAt < cutoff).OrderBy(m => m.Id).Select(m => m.Id).Take(Batch).ToListAsync(ct);
            if (ids.Count == 0) break;
            outbox += await db.Outbox.Where(m => ids.Contains(m.Id)).ExecuteDeleteAsync(ct);
            if (ids.Count < Batch) break;
        }
        for (var i = 0; i < MaxBatchesPerRun; i++)
        {
            var ids = await db.ProcessedMessages.Where(m => m.ProcessedAt < cutoff).Select(m => m.MessageId).Take(Batch).ToListAsync(ct);
            if (ids.Count == 0) break;
            inbox += await db.ProcessedMessages.Where(m => ids.Contains(m.MessageId)).ExecuteDeleteAsync(ct);
            if (ids.Count < Batch) break;
        }
        if (outbox + inbox > 0)
            log.LogInformation("Retention: removed {Outbox} sent outbox and {Inbox} inbox row(s) older than {Days} days", outbox, inbox, days);
    }
}
