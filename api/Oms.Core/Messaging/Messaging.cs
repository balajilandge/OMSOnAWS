using System.Net.Http.Json;
using System.Text.Json;
using Amazon.SQS;
using Amazon.SQS.Model;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.Diagnostics;
using Oms.Core.Data;
using Oms.Core.Observability;
using Oms.Core.Tenancy;

namespace Oms.Core.Messaging;

public interface IEventPublisher
{
    /// <summary>Adds the event to the outbox; it is saved by the next SaveChanges together with the business change.</summary>
    void Publish(IntegrationEvent e);
    bool HasPending { get; }
}

public interface IEventHandler<in TEvent> where TEvent : IntegrationEvent
{
    /// <summary>Make changes on the service's DbContext; the consumer saves them (with the inbox record) in one transaction.</summary>
    Task HandleAsync(TEvent e, CancellationToken ct);
}

/// <summary>Work the service runs on the outbox-sweep cadence (e.g. saga timeouts): every 5 s locally, every 5 min on AWS.</summary>
public interface IPeriodicTask
{
    Task RunAsync(CancellationToken ct);
}

/// <summary>Handles one incoming envelope (tenant, de-duplication, handler). SQL services use EventConsumer; others plug in their own.</summary>
public interface IEventProcessor
{
    Task ProcessAsync(EventEnvelope env, CancellationToken ct);
}

/// <summary>Sends this service's unsent outbox rows (implemented by OutboxDispatcher).</summary>
public interface IOutboxFlusher
{
    Task<int> DispatchAsync(int max = 100, CancellationToken ct = default);
}

public interface IEventTransport
{
    Task SendAsync(string service, IReadOnlyList<EventEnvelope> batch, CancellationToken ct);
}

internal sealed class OutboxEventPublisher<TContext>(TContext db, ITenantContext tenant) : IEventPublisher where TContext : OmsDbContextBase
{
    public bool HasPending { get; private set; }

    public void Publish(IntegrationEvent e)
    {
        db.Outbox.Add(new OutboxMessage
        {
            MessageId = Guid.NewGuid(),
            Type = e.GetType().Name,
            Tenant = tenant.Tenant ?? throw new InvalidOperationException($"No tenant set for event {e.GetType().Name}."),
            Payload = JsonSerializer.Serialize(e, e.GetType(), EventJson.Options),
            OccurredAt = DateTime.UtcNow,
            TraceParent = OmsTracing.CurrentTraceParent(),
        });
        HasPending = true;
    }
}

/// <summary>Sends unsent outbox rows to every subscribing service. Safe to run concurrently: consumers de-duplicate.</summary>
public sealed class OutboxDispatcher<TContext>(TContext db, IEventTransport transport, ILogger<OutboxDispatcher<TContext>> log)
    : IOutboxFlusher where TContext : OmsDbContextBase
{
    public async Task<int> DispatchAsync(int max = 100, CancellationToken ct = default)
    {
        var batch = await db.Outbox.Where(m => m.SentAt == null && m.Attempts < 50).OrderBy(m => m.Id).Take(max).ToListAsync(ct);
        if (batch.Count == 0) return 0;

        var sent = 0;
        foreach (var group in batch.GroupBy(m => m.Type))
        {
            // One producer span per message, in the trace of the change that raised it; the envelope carries it on.
            var spans = group.Select(m =>
            {
                var span = OmsTracing.StartLinked($"publish {m.Type}", ActivityKind.Producer, m.TraceParent);
                span?.SetTag("oms.event_type", m.Type);
                span?.SetTag("oms.tenant", m.Tenant);
                return span;
            }).ToList();
            var envelopes = group.Zip(spans, (m, span) => new EventEnvelope(m.MessageId, m.Type, m.Tenant, m.OccurredAt, m.Payload,
                span is null ? m.TraceParent : $"00-{span.TraceId.ToHexString()}-{span.SpanId.ToHexString()}-01")).ToList();
            try
            {
                foreach (var service in EventRoutes.Subscribers.GetValueOrDefault(group.Key) ?? [])
                    await transport.SendAsync(service, envelopes, ct);
                foreach (var span in spans) span?.Dispose();
                foreach (var m in group) m.SentAt = DateTime.UtcNow;
                sent += envelopes.Count;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                foreach (var span in spans) { span?.SetStatus(ActivityStatusCode.Error, ex.Message); span?.Dispose(); }
                foreach (var m in group)
                {
                    m.Attempts++;
                    m.LastError = ex.Message.Length > 1000 ? ex.Message[..1000] : ex.Message;
                }
                log.LogWarning(ex, "Could not send {Count} {Type} event(s); will retry", envelopes.Count, group.Key);
            }
        }
        await db.SaveChangesAsync(ct);
        return sent;
    }
}

/// <summary>Handles one incoming event: tenant from the envelope, de-duplicated via the inbox, saved in one transaction.</summary>
public sealed class EventConsumer<TContext>(IServiceProvider services, ILogger<EventConsumer<TContext>> log)
    : IEventProcessor where TContext : OmsDbContextBase
{
    public async Task ProcessAsync(EventEnvelope env, CancellationToken ct)
    {
        using var span = EventHandlerInvoker.StartConsumerSpan(env);
        await using var scope = services.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        sp.GetRequiredService<TenantContext>().Set(env.Tenant);
        var db = sp.GetRequiredService<TContext>();

        if (await db.ProcessedMessages.AnyAsync(p => p.MessageId == env.Id, ct))
        {
            log.LogInformation("Skipping duplicate {Type} {Id}", env.Type, env.Id);
            return;
        }
        if (!await EventHandlerInvoker.InvokeAsync(sp, env, log, ct)) return;
        db.ProcessedMessages.Add(new ProcessedMessage { MessageId = env.Id, Type = env.Type, ProcessedAt = DateTime.UtcNow });
        await db.SaveChangesAsync(ct);
        log.LogInformation("Handled {Type} {Id} for {Tenant}", env.Type, env.Id, env.Tenant);

        if (sp.GetRequiredService<IEventPublisher>().HasPending)
        {
            try { await sp.GetRequiredService<OutboxDispatcher<TContext>>().DispatchAsync(ct: ct); }
            catch (Exception ex) { log.LogWarning(ex, "Outbox dispatch after {Type} failed; the sweeper will retry", env.Type); }
        }
    }
}

/// <summary>Finds this service's handler for an envelope and runs it. Returns false when the service doesn't handle the type.</summary>
public static class EventHandlerInvoker
{
    /// <summary>Consumer span "process {Type}", continuing the sender's trace (an X-Ray segment of this service).</summary>
    public static Activity? StartConsumerSpan(EventEnvelope env)
    {
        var span = OmsTracing.StartLinked($"process {env.Type}", ActivityKind.Consumer, env.Trace);
        span?.SetTag("oms.event_type", env.Type);
        span?.SetTag("oms.tenant", env.Tenant);
        span?.SetTag("messaging.message.id", env.Id.ToString());
        return span;
    }

    public static async Task<bool> InvokeAsync(IServiceProvider sp, EventEnvelope env, ILogger log, CancellationToken ct)
    {
        if (!EventRoutes.Types.TryGetValue(env.Type, out var type)) { log.LogWarning("Unknown event type {Type}", env.Type); return false; }
        var handlerType = typeof(IEventHandler<>).MakeGenericType(type);
        var handler = sp.GetService(handlerType);
        if (handler is null) { log.LogWarning("No handler for {Type} in this service", env.Type); return false; }
        var evt = JsonSerializer.Deserialize(env.Payload, type, EventJson.Options)!;
        try
        {
            await (Task)handlerType.GetMethod(nameof(IEventHandler<IntegrationEvent>.HandleAsync))!.Invoke(handler, [evt, ct])!;
        }
        catch (Exception ex)
        {
            Activity.Current?.SetStatus(ActivityStatusCode.Error, ex.Message);
            throw;
        }
        return true;
    }
}

internal sealed class SqsEventTransport(IAmazonSQS sqs, IOptions<MessagingOptions> options) : IEventTransport
{
    public async Task SendAsync(string service, IReadOnlyList<EventEnvelope> batch, CancellationToken ct)
    {
        var url = options.Value.Queues.GetValueOrDefault(service) ?? throw new InvalidOperationException($"Messaging:Queues:{service} is not configured.");
        foreach (var chunk in batch.Chunk(10))
        {
            var response = await sqs.SendMessageBatchAsync(new SendMessageBatchRequest
            {
                QueueUrl = url,
                Entries = chunk.Select((m, i) => new SendMessageBatchRequestEntry(i.ToString(), JsonSerializer.Serialize(m, EventJson.Options))).ToList(),
            }, ct);
            if (response.Failed is { Count: > 0 } failed)
                throw new InvalidOperationException($"SQS rejected {failed.Count} message(s) for {service}: {failed[0].Message}");
        }
    }
}

/// <summary>Local development: POSTs events to the other service's /api/{service}/internal/events endpoint.</summary>
internal sealed class HttpEventTransport(HttpClient http, IOptions<MessagingOptions> options) : IEventTransport
{
    public async Task SendAsync(string service, IReadOnlyList<EventEnvelope> batch, CancellationToken ct)
    {
        var baseUrl = options.Value.Endpoints.GetValueOrDefault(service) ?? throw new InvalidOperationException($"Messaging:Endpoints:{service} is not configured.");
        using var response = await http.PostAsJsonAsync($"{baseUrl.TrimEnd('/')}/api/{service}/internal/events", batch, EventJson.Options, ct);
        response.EnsureSuccessStatusCode();
    }
}

/// <summary>Re-sends unsent outbox rows (a periodic task: every 5 s locally, every 5 min on AWS).</summary>
public sealed class OutboxDispatchTask<TContext>(IServiceProvider services) : IPeriodicTask where TContext : OmsDbContextBase
{
    public async Task RunAsync(CancellationToken ct)
    {
        await using var scope = services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<OutboxDispatcher<TContext>>().DispatchAsync(500, ct);
    }
}

/// <summary>Runs the periodic tasks every 5 seconds when running as a normal process (local dev). On AWS a schedule does this.</summary>
public sealed class PeriodicTaskRunner(IServiceProvider services, ILogger<PeriodicTaskRunner> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
                foreach (var task in services.GetServices<IPeriodicTask>()) await task.RunAsync(stoppingToken);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { log.LogWarning(ex, "Periodic task failed"); }
        }
    }
}

public static class MessagingServiceCollectionExtensions
{
    public static IServiceCollection AddOmsTenancy(this IServiceCollection services)
    {
        services.AddScoped<TenantContext>();
        services.AddScoped<ITenantContext>(sp => sp.GetRequiredService<TenantContext>());
        return services;
    }

    public static IServiceCollection AddOmsMessaging<TContext>(this IServiceCollection services, IConfiguration config)
        where TContext : OmsDbContextBase
    {
        services.AddOmsEventTransport(config);
        services.AddScoped<IEventPublisher, OutboxEventPublisher<TContext>>();
        services.AddScoped<OutboxDispatcher<TContext>>();
        services.AddScoped<IOutboxFlusher>(sp => sp.GetRequiredService<OutboxDispatcher<TContext>>());
        services.AddSingleton<EventConsumer<TContext>>();
        services.AddSingleton<IEventProcessor>(sp => sp.GetRequiredService<EventConsumer<TContext>>());
        services.AddSingleton<IPeriodicTask, OutboxDispatchTask<TContext>>();
        services.AddSingleton<IPeriodicTask, MessageRetentionTask<TContext>>();
        return services;
    }

    /// <summary>SQS on AWS (Messaging:Transport=Sqs), HTTP between local processes otherwise.</summary>
    public static IServiceCollection AddOmsEventTransport(this IServiceCollection services, IConfiguration config)
    {
        services.Configure<MessagingOptions>(config.GetSection("Messaging"));
        if (string.Equals(config["Messaging:Transport"], "Sqs", StringComparison.OrdinalIgnoreCase))
        {
            services.AddSingleton<IAmazonSQS>(_ => new AmazonSQSClient());
            services.AddSingleton<IEventTransport, SqsEventTransport>();
        }
        else
        {
            services.AddHttpClient<IEventTransport, HttpEventTransport>();
        }
        return services;
    }

    public static IServiceCollection AddEventHandler<TEvent, THandler>(this IServiceCollection services)
        where TEvent : IntegrationEvent where THandler : class, IEventHandler<TEvent> =>
        services.AddScoped<IEventHandler<TEvent>, THandler>();
}
