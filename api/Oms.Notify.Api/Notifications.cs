using Microsoft.Extensions.Options;
using Oms.Core.Messaging;
using Oms.Core.Tenancy;

namespace Oms.Notify.Api;

/// <summary>Sends one SMS through the gateway and records it in the (masked) SMS log.</summary>
public class SmsSender(ISmsGateway gateway, INotifyStore store, ITenantContext tenant, IOptions<SmsOptions> options, ILogger<SmsSender> log)
{
    public async Task SendAsync(string purpose, string to, string text, string? reference, string? secretCode, CancellationToken ct)
    {
        var t = tenant.Tenant!;
        var masked = secretCode is null ? text : text.Replace(secretCode, "••••••");
        var record = new SmsRecord(t, Guid.NewGuid(), DateTime.UtcNow, purpose, SmsText.MaskPhone(to), masked, "Sending", gateway.Name, null, null, reference,
            gateway.IsSimulated && options.Value.ExposeSimulatedOtp ? secretCode : null);
        try
        {
            var result = await gateway.SendAsync(new SmsMessage(to, SmsText.SenderId(t), text), ct);
            await store.SaveSmsAsync(record with
            {
                Status = !result.Accepted ? "Failed" : gateway.IsSimulated ? "Simulated" : "Sent",
                ProviderMessageId = result.ProviderMessageId, Error = result.Error,
            }, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await store.SaveSmsAsync(record with { Status = "Failed", Error = ex.Message.Length > 300 ? ex.Message[..300] : ex.Message }, ct);
            log.LogWarning(ex, "SMS {Purpose} for {Reference} failed; the message will be retried", purpose, reference);
            throw;   // SQS redelivers; after 5 attempts the message goes to the dead-letter queue
        }
    }
}

/// <summary>Inbox for a service without SQL: DynamoDB conditional write (AWS) / in-memory set (local).</summary>
public sealed class NotifyEventProcessor(IServiceProvider services, ILogger<NotifyEventProcessor> log) : IEventProcessor
{
    public async Task ProcessAsync(EventEnvelope env, CancellationToken ct)
    {
        using var span = EventHandlerInvoker.StartConsumerSpan(env);
        await using var scope = services.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        sp.GetRequiredService<TenantContext>().Set(env.Tenant);
        var store = sp.GetRequiredService<INotifyStore>();
        if (!await store.TryMarkProcessedAsync(env.Id, ct)) { log.LogInformation("Skipping duplicate {Type} {Id}", env.Type, env.Id); return; }
        try
        {
            await EventHandlerInvoker.InvokeAsync(sp, env, log, ct);
            log.LogInformation("Handled {Type} {Id} for {Tenant}", env.Type, env.Id, env.Tenant);
        }
        catch
        {
            await store.UnmarkProcessedAsync(env.Id, ct);   // let the retry run the handler again
            throw;
        }
    }
}

public class CustomerRegisteredHandler(INotifyStore store, ITenantContext tenant) : IEventHandler<CustomerRegistered>
{
    public async Task HandleAsync(CustomerRegistered e, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(e.Phone)) await store.UpsertContactAsync(tenant.Tenant!, new Contact(e.CustomerId, e.FullName, e.Phone), ct);
    }
}

public class CustomerPhoneVerifiedHandler(INotifyStore store, ITenantContext tenant) : IEventHandler<CustomerPhoneVerified>
{
    public Task HandleAsync(CustomerPhoneVerified e, CancellationToken ct) =>
        store.UpsertContactAsync(tenant.Tenant!, new Contact(e.CustomerId, e.FullName, e.Phone), ct);
}

public class SendOtpSmsHandler(SmsSender sms, ITenantContext tenant) : IEventHandler<SendOtpSms>
{
    public Task HandleAsync(SendOtpSms e, CancellationToken ct)
    {
        if (e.ExpiresAt < DateTime.UtcNow) return Task.CompletedTask;   // too late to be useful
        var minutes = Math.Max(1, (int)Math.Ceiling((e.ExpiresAt - DateTime.UtcNow).TotalMinutes));
        return sms.SendAsync($"Otp:{e.Purpose}", e.Phone, SmsText.Otp(tenant.Tenant!, e.Code, e.Purpose, minutes), $"challenge {e.ChallengeId:N}", e.Code, ct);
    }
}

public class OrderOutcomeHandler(SmsSender sms, INotifyStore store, ITenantContext tenant, ILogger<OrderOutcomeHandler> log) : IEventHandler<OrderOutcome>
{
    public async Task HandleAsync(OrderOutcome e, CancellationToken ct)
    {
        var contact = await store.GetContactAsync(tenant.Tenant!, e.CustomerId, ct);
        if (contact is null)
        {
            log.LogWarning("No mobile number for customer {Customer}; order {Order} SMS skipped", e.CustomerId, e.OrderNumber);
            await store.SaveSmsAsync(new SmsRecord(tenant.Tenant!, Guid.NewGuid(), DateTime.UtcNow, $"Order:{e.Outcome}", "-", "(no mobile number on file)",
                "Skipped", "-", null, null, e.OrderNumber, null), ct);
            return;
        }
        await sms.SendAsync($"Order:{e.Outcome}", contact.Phone, SmsText.Order(tenant.Tenant!, e), e.OrderNumber, null, ct);
    }
}
