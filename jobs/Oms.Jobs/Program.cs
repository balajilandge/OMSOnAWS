using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Oms.Core.Cash;
using Oms.Core.Data;
using Oms.Core.Messaging;
using Oms.Core.Observability;
using Oms.Core.Orders;
using Oms.Jobs;

// Usage: Oms.Jobs <job-name>   (or set OMS_JOB). Runs the job once per tenant.
// Exit code 0 = success for every tenant, 1 = failed for at least one tenant, 2 = bad usage.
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
var config = builder.Configuration;
builder.Services.AddOmsTenancy();
builder.Services.AddTransient(jobType);
builder.Services.AddOmsTracing(config, $"omsonaws-job-{jobName}");   // X-Ray: one trace per job run per tenant

// Each job only touches the database of the service that owns its data.
if (jobType == typeof(ApxSyncJob))
{
    var cs = OmsDatabase.ConnectionString(config, "Orders");
    builder.Services.AddDbContext<OrdersDbContext>(o => o.UseSqlServer(cs, sql => sql.EnableRetryOnFailure(3)));
    builder.Services.AddOmsMessaging<OrdersDbContext>(config);   // saga commands → Cash service
    builder.Services.AddScoped<OrderSagaOrchestrator>();
}
else
{
    var cs = OmsDatabase.ConnectionString(config, "Cash");
    builder.Services.AddDbContext<CashDbContext>(o => o.UseSqlServer(cs, sql => sql.EnableRetryOnFailure(3)));
}

using var host = builder.Build();
OmsTracing.Start(host.Services);
var logger = host.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Oms.Jobs");
var exitCode = jobType == typeof(ApxSyncJob)
    ? await JobRunner.RunAsync<OrdersDbContext>(jobName, jobType, host.Services, logger)
    : await JobRunner.RunAsync<CashDbContext>(jobName, jobType, host.Services, logger);
OmsTracing.Flush(host.Services);
return exitCode;
