using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Oms.Core.Data;
using Oms.Core.Domain;
using Oms.Core.Messaging;
using Oms.Core.Observability;
using Oms.Core.Tenancy;

namespace Oms.Jobs;

public interface IBatchJob
{
    /// <summary>Runs one pass for the current tenant. Returns the number of items processed and a short summary.</summary>
    Task<(int Processed, string Summary)> RunAsync(CancellationToken ct);
}

public static class JobRunner
{
    /// <summary>
    /// Runs the job for each tenant in its own scope (tenant context set, so every query is filtered), records a JobRun
    /// per tenant (visible in that tenant's back office), sends any events raised, and maps the outcome to an exit code.
    /// </summary>
    public static async Task<int> RunAsync<TContext>(string name, Type jobType, IServiceProvider services, ILogger logger)
        where TContext : OmsDbContextBase
    {
        var failed = 0;
        foreach (var tenant in Tenants.All)
        {
            using var span = OmsTracing.Source.StartActivity($"job {name}", System.Diagnostics.ActivityKind.Server);
            span?.SetTag("oms.tenant", tenant.Code);
            span?.SetTag("oms.job", name);
            await using var scope = services.CreateAsyncScope();
            var sp = scope.ServiceProvider;
            sp.GetRequiredService<TenantContext>().Set(tenant.Code);
            var db = sp.GetRequiredService<TContext>();
            var runs = db.Set<JobRun>();

            var run = new JobRun { JobName = name };
            runs.Add(run);
            await db.SaveChangesAsync();
            logger.LogInformation("Job {Job} started for {Tenant} (run {RunId})", name, tenant.Code, run.Id);
            try
            {
                var (processed, summary) = await ((IBatchJob)sp.GetRequiredService(jobType)).RunAsync(CancellationToken.None);
                span?.SetTag("oms.items", processed);   // an idle run (0 items) is not kept in X-Ray
                run.Status = JobRunStatus.Succeeded;
                run.ItemsProcessed = processed;
                run.Message = summary;
                logger.LogInformation("Job {Job} succeeded for {Tenant}: {Summary}", name, tenant.Code, summary);
            }
            catch (Exception ex)
            {
                failed++;
                span?.SetStatus(System.Diagnostics.ActivityStatusCode.Error, ex.Message);
                logger.LogError(ex, "Job {Job} failed for {Tenant}", name, tenant.Code);
                db.ChangeTracker.Clear();
                db.Attach(run);
                run.Status = JobRunStatus.Failed;
                run.Message = ex.Message.Length > 2000 ? ex.Message[..2000] : ex.Message;
            }
            finally
            {
                run.FinishedAt = DateTime.UtcNow;
                await db.SaveChangesAsync();
            }

            if (sp.GetService<IEventPublisher>() is { HasPending: true })
            {
                var sent = await sp.GetRequiredService<OutboxDispatcher<TContext>>().DispatchAsync(1000);
                logger.LogInformation("Sent {Count} event(s) for {Tenant}", sent, tenant.Code);
            }
        }
        return failed == 0 ? 0 : 1;
    }
}
