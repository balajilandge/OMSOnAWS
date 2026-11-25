using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Oms.Core.Data;
using Oms.Jobs;

// Usage: Oms.Jobs <job-name>   (or set OMS_JOB). Exit code 0 = success, 1 = job failed, 2 = bad usage.
var jobName = args.FirstOrDefault(a => !a.StartsWith('-')) ?? Environment.GetEnvironmentVariable("OMS_JOB");
var jobs = new Dictionary<string, Type>
{
    [AnbCashDepositJob.Name] = typeof(AnbCashDepositJob),
    [AnbWithdrawalsJob.Name] = typeof(AnbWithdrawalsJob),
    [ApxSyncJob.Name] = typeof(ApxSyncJob),
};
if (jobName is null || !jobs.TryGetValue(jobName, out var jobType))
{
    Console.Error.WriteLine($"Specify a job: {string.Join(" | ", jobs.Keys)}");
    return 2;
}

var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { Args = args, ContentRootPath = AppContext.BaseDirectory });
var cs = OmsDatabase.ConnectionString(builder.Configuration.GetConnectionString("OmsDb"), builder.Configuration["Database:Password"]);
builder.Services.AddDbContext<OmsDbContext>(o => o.UseSqlServer(cs, sql => sql.EnableRetryOnFailure(3)));
builder.Services.AddTransient(jobType);

using var host = builder.Build();
using var scope = host.Services.CreateScope();
var job = (IBatchJob)scope.ServiceProvider.GetRequiredService(jobType);
var db = scope.ServiceProvider.GetRequiredService<OmsDbContext>();
var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("Oms.Jobs");
return await JobRunner.RunAsync(jobName, job, db, logger);
