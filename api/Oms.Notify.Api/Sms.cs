using Microsoft.Extensions.Options;
using Oms.Core.Tenancy;

namespace Oms.Notify.Api;

public class SmsOptions
{
    /// <summary>"Simulated" (default: nothing leaves the system) or "Http" (the real provider adapter, still a placeholder).</summary>
    public string Provider { get; set; } = "Simulated";
    /// <summary>Test environments only: keep the OTP code of simulated messages so testers can read it in the SMS log.</summary>
    public bool ExposeSimulatedOtp { get; set; }
    public HttpGatewayOptions Http { get; set; } = new();
}

public class HttpGatewayOptions
{
    public string BaseUrl { get; set; } = "";
    /// <summary>From Secrets Manager (omsonaws/sms-gateway) on AWS; never in config files.</summary>
    public string ApiKey { get; set; } = "";
}

public record SmsMessage(string To, string SenderId, string Text);
public record SmsSendResult(bool Accepted, string? ProviderMessageId, string? Error);

/// <summary>The external SMS gateway. Swap implementations by configuration (Sms:Provider).</summary>
public interface ISmsGateway
{
    string Name { get; }
    bool IsSimulated { get; }
    Task<SmsSendResult> SendAsync(SmsMessage message, CancellationToken ct);
}

/// <summary>Placeholder gateway: records the SMS without sending it (the body is never logged).</summary>
public sealed class SimulatedSmsGateway(ILogger<SimulatedSmsGateway> log) : ISmsGateway
{
    public string Name => "Simulated";
    public bool IsSimulated => true;

    public Task<SmsSendResult> SendAsync(SmsMessage message, CancellationToken ct)
    {
        var id = "SIM-" + Guid.NewGuid().ToString("N")[..12];
        log.LogInformation("SIMULATED SMS {Id} to {To} from {Sender} ({Length} chars)", id, SmsText.MaskPhone(message.To), message.SenderId, message.Text.Length);
        return Task.FromResult(new SmsSendResult(true, id, null));
    }
}

/// <summary>
/// PLACEHOLDER for the real SMS provider (e.g. Unifonic, Taqnyat, Twilio). Selected with Sms:Provider=Http.
/// TODO when the provider is chosen:
///   1. POST {BaseUrl}/messages with { to, from: SenderId, body } and the API key header the provider expects;
///   2. map the response to SmsSendResult (provider message id / error) and treat 429/5xx as retryable (throw);
///   3. register the sender IDs (AlphaCap, AlRajhiCap) with the provider / CST;
///   4. add a delivery-receipt webhook (/api/notify/dlr) to update the SMS log.
/// </summary>
public sealed class HttpSmsGateway(HttpClient http, IOptions<SmsOptions> options, ILogger<HttpSmsGateway> log) : ISmsGateway
{
    public string Name => "Http";
    public bool IsSimulated => false;

    public Task<SmsSendResult> SendAsync(SmsMessage message, CancellationToken ct)
    {
        _ = http; _ = options;
        log.LogError("SMS provider integration is not implemented yet (Sms:Provider=Http); message to {To} not sent", SmsText.MaskPhone(message.To));
        throw new NotImplementedException("The external SMS gateway call is a placeholder. Implement HttpSmsGateway.SendAsync.");
    }
}

/// <summary>Sender IDs and message texts per tenant (English now; Arabic templates can be added per tenant).</summary>
public static class SmsText
{
    public static string SenderId(string tenant) => tenant switch { "ALC" => "AlphaCap", "ARC" => "AlRajhiCap", _ => "OMS" };

    public static string Otp(string tenant, string code, string purpose, int minutes) =>
        $"{Tenants.Find(tenant)?.Name}: {code} is your {(purpose == "PhoneVerification" ? "verification" : "sign-in")} code. It expires in {minutes} minutes. Never share it.";

    public static string Order(string tenant, Oms.Core.Messaging.OrderOutcome o)
    {
        var who = Tenants.Find(tenant)?.Name;
        return o.Outcome switch
        {
            "Confirmed" => $"{who}: order {o.OrderNumber} confirmed. {(o.Side == Oms.Core.Domain.OrderSide.Buy ? "Bought" : "Sold")} {o.Units:N4} units of {o.FundCode} at NAV {o.Nav:N4}. Amount SAR {o.Amount:N2}.",
            "Rejected" => $"{who}: order {o.OrderNumber} for {o.FundCode} was rejected. {o.Reason}",
            _ => $"{who}: order {o.OrderNumber} for {o.FundCode} could not be settled and was reversed. {o.Reason}",
        };
    }

    public static string MaskPhone(string phone) => phone.Length <= 4 ? "****" : new string('•', phone.Length - 4) + phone[^4..];
}
