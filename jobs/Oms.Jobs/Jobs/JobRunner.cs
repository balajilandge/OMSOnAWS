using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Oms.Core.Data;
using Oms.Core.Domain;

namespace Oms.Jobs;

public interface IBatchJob
{
    /// <summary>Runs one pass. Returns the number of items processed and a short summary.</summary>
    Task<(int Processed, string Summary)> RunAsync(CancellationToken ct);
}

public static class JobRunner
{
    /// <summary>Records the run in JobRuns (visible in the back office) and maps the outcome to an exit code for ECS.</summary>
    public static async Task<int> RunAsync(string name, IBatchJob job, OmsDbContext db, ILogger logger)
    {
        var run = new JobRun { JobName = name };
        db.JobRuns.Add(run);
        await db.SaveChangesAsync();
        logger.LogInformation("Job {Job} started (run {RunId})", name, run.Id);

        try
        {
            var (processed, summary) = await job.RunAsync(CancellationToken.None);
            run.Status = JobRunStatus.Succeeded;
            run.ItemsProcessed = processed;
            run.Message = summary;
            logger.LogInformation("Job {Job} succeeded: {Summary}", name, summary);
            return 0;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Job {Job} failed", name);
            db.ChangeTracker.Clear();
            db.Attach(run);
            run.Status = JobRunStatus.Failed;
            run.Message = ex.Message.Length > 2000 ? ex.Message[..2000] : ex.Message;
            return 1;
        }
        finally
        {
            run.FinishedAt = DateTime.UtcNow;
            await db.SaveChangesAsync();
        }
    }
}
