using System.Text.Json;
using System.Text.Json.Serialization;
using Oms.Core.Domain;

namespace Oms.Core.Messaging;

/// <summary>Integration events between the microservices. Every event travels with its tenant (see <see cref="EventEnvelope"/>).</summary>
public abstract record IntegrationEvent;

/// <summary>Auth → KYC: a customer signed up.</summary>
public sealed record CustomerRegistered(int CustomerId, string FullName, string Email, string? Phone) : IntegrationEvent;

/// <summary>KYC → Auth, Cash, Orders: a KYC decision. Approved opens the cash account and allows trading.</summary>
public sealed record KycStatusChanged(int CustomerId, string FullName, string Email, KycStatus Status) : IntegrationEvent;

// ---- Order saga (orchestrated by the Orders service). Commands: Orders → Cash. Replies: Cash → Orders. ----
// Every message carries the saga id and order id. Cash handles each command idempotently per order, so the
// orchestrator can safely re-send a command after a timeout.

/// <summary>Command: check the available balance and hold the buy amount.</summary>
public sealed record ReserveCash(Guid SagaId, int OrderId, string OrderNumber, int CustomerId, decimal Amount) : IntegrationEvent;

/// <summary>Command: debit the held amount (the buy order was executed).</summary>
public sealed record CaptureCash(Guid SagaId, int OrderId, string OrderNumber, int CustomerId, decimal Amount) : IntegrationEvent;

/// <summary>Command (compensation): release the hold (order cancelled, or the saga is unwinding).</summary>
public sealed record ReleaseCash(Guid SagaId, int OrderId, string OrderNumber, int CustomerId) : IntegrationEvent;

/// <summary>Command: credit the proceeds of an executed sell order.</summary>
public sealed record CreditCash(Guid SagaId, int OrderId, string OrderNumber, int CustomerId, decimal Amount) : IntegrationEvent;

/// <summary>Reply: amount held; the buy order can be executed.</summary>
public sealed record CashReserved(Guid SagaId, int OrderId, decimal Available) : IntegrationEvent;

/// <summary>Reply: the buy order cannot be funded (insufficient balance, no account, cancelled).</summary>
public sealed record CashReservationFailed(Guid SagaId, int OrderId, string Reason) : IntegrationEvent;

/// <summary>Reply: the held amount was debited.</summary>
public sealed record CashCaptured(Guid SagaId, int OrderId, decimal BalanceAfter) : IntegrationEvent;

/// <summary>Reply: the debit failed (no active hold); the orchestrator compensates.</summary>
public sealed record CashCaptureFailed(Guid SagaId, int OrderId, string Reason) : IntegrationEvent;

/// <summary>Reply: the hold is released (or there was none).</summary>
public sealed record CashReleased(Guid SagaId, int OrderId) : IntegrationEvent;

/// <summary>Reply: sell proceeds credited.</summary>
public sealed record CashCredited(Guid SagaId, int OrderId, decimal BalanceAfter) : IntegrationEvent;

/// <summary>Reply: the credit failed; the orchestrator compensates.</summary>
public sealed record CashCreditFailed(Guid SagaId, int OrderId, string Reason) : IntegrationEvent;

// ---- Notifications (SMS) ----

/// <summary>
/// Command: Auth → Notifications. Deliver a one-time password by SMS. The code is only in this message (never logged,
/// masked in the SMS log); Auth keeps just its hash.
/// </summary>
public sealed record SendOtpSms(Guid ChallengeId, int UserId, string Phone, string Code, string Purpose, DateTime ExpiresAt) : IntegrationEvent;

/// <summary>Orders → Notifications: an order's saga finished (Completed, Rejected or Failed); the customer gets an SMS.</summary>
public sealed record OrderOutcome(int OrderId, string OrderNumber, int CustomerId, OrderSide Side, string FundCode, string FundName,
    decimal? Units, decimal? Nav, decimal? Amount, string Outcome, string? Reason) : IntegrationEvent;

/// <summary>Auth → Notifications: a customer's verified mobile number (registration or change).</summary>
public sealed record CustomerPhoneVerified(int CustomerId, string FullName, string Phone) : IntegrationEvent;

/// <summary>Which services consume which event (one SQS queue per service).</summary>
public static class EventRoutes
{
    public static readonly IReadOnlyDictionary<string, string[]> Subscribers = new Dictionary<string, string[]>
    {
        [nameof(CustomerRegistered)] = ["kyc", "notify"],
        [nameof(CustomerPhoneVerified)] = ["notify"],
        [nameof(SendOtpSms)] = ["notify"],
        [nameof(OrderOutcome)] = ["notify"],
        [nameof(KycStatusChanged)] = ["auth", "cash", "orders"],
        [nameof(ReserveCash)] = ["cash"],
        [nameof(CaptureCash)] = ["cash"],
        [nameof(ReleaseCash)] = ["cash"],
        [nameof(CreditCash)] = ["cash"],
        [nameof(CashReserved)] = ["orders"],
        [nameof(CashReservationFailed)] = ["orders"],
        [nameof(CashCaptured)] = ["orders"],
        [nameof(CashCaptureFailed)] = ["orders"],
        [nameof(CashReleased)] = ["orders"],
        [nameof(CashCredited)] = ["orders"],
        [nameof(CashCreditFailed)] = ["orders"],
    };

    public static readonly IReadOnlyDictionary<string, Type> Types = new[]
    {
        typeof(CustomerRegistered), typeof(KycStatusChanged),
        typeof(ReserveCash), typeof(CaptureCash), typeof(ReleaseCash), typeof(CreditCash),
        typeof(CashReserved), typeof(CashReservationFailed), typeof(CashCaptured), typeof(CashCaptureFailed),
        typeof(CashReleased), typeof(CashCredited), typeof(CashCreditFailed),
        typeof(SendOtpSms), typeof(OrderOutcome), typeof(CustomerPhoneVerified),
    }.ToDictionary(t => t.Name);

    public static readonly string[] Services = ["auth", "kyc", "cash", "orders", "notify"];
}

/// <summary>
/// What goes on the wire: the event JSON plus its id (for de-duplication), type, tenant and the W3C traceparent of the
/// span that sent it (so the consumer continues the same X-Ray trace).
/// </summary>
public sealed record EventEnvelope(Guid Id, string Type, string Tenant, DateTime OccurredAt, string Payload, string? Trace = null);

/// <summary>An event saved in the same transaction as the change that raised it, sent afterwards (transactional outbox).</summary>
public class OutboxMessage
{
    public long Id { get; set; }
    public Guid MessageId { get; set; }
    public string Type { get; set; } = "";
    public string Tenant { get; set; } = "";
    public string Payload { get; set; } = "";
    public DateTime OccurredAt { get; set; }
    public DateTime? SentAt { get; set; }
    public int Attempts { get; set; }
    public string? LastError { get; set; }
    /// <summary>Trace of the change that raised the event (W3C traceparent).</summary>
    public string? TraceParent { get; set; }
}

/// <summary>An event this service already handled (inbox), so redelivered messages are ignored.</summary>
public class ProcessedMessage
{
    public Guid MessageId { get; set; }
    public string Type { get; set; } = "";
    public DateTime ProcessedAt { get; set; }
}

public class MessagingOptions
{
    /// <summary>"Sqs" on AWS; "Http" locally (events are POSTed straight to the other services).</summary>
    public string Transport { get; set; } = "Http";
    /// <summary>Service name → SQS queue URL.</summary>
    public Dictionary<string, string> Queues { get; set; } = [];
    /// <summary>Service name → base URL (HTTP transport).</summary>
    public Dictionary<string, string> Endpoints { get; set; } = [];
}

public static class EventJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };
}
