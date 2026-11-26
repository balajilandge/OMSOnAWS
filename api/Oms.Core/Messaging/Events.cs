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

/// <summary>Orders → Cash: a buy order needs its cash reserved.</summary>
public sealed record OrderPlaced(int OrderId, string OrderNumber, int CustomerId, decimal Amount) : IntegrationEvent;

/// <summary>Orders → Cash: release any reservation for this order.</summary>
public sealed record OrderCancelled(int OrderId, string OrderNumber, int CustomerId, OrderSide Side) : IntegrationEvent;

/// <summary>Orders (APX sync job) → Cash: settle the order. Buy debits the reserved cash; sell credits the proceeds.</summary>
public sealed record OrderExecuted(int OrderId, string OrderNumber, int CustomerId, OrderSide Side, decimal Amount) : IntegrationEvent;

/// <summary>Cash → Orders: the buy order's cash is reserved; it can now be executed.</summary>
public sealed record CashReserved(int OrderId) : IntegrationEvent;

/// <summary>Cash → Orders: the buy order cannot be funded.</summary>
public sealed record CashReservationFailed(int OrderId, string Reason) : IntegrationEvent;

/// <summary>Which services consume which event (one SQS queue per service).</summary>
public static class EventRoutes
{
    public static readonly IReadOnlyDictionary<string, string[]> Subscribers = new Dictionary<string, string[]>
    {
        [nameof(CustomerRegistered)] = ["kyc"],
        [nameof(KycStatusChanged)] = ["auth", "cash", "orders"],
        [nameof(OrderPlaced)] = ["cash"],
        [nameof(OrderCancelled)] = ["cash"],
        [nameof(OrderExecuted)] = ["cash"],
        [nameof(CashReserved)] = ["orders"],
        [nameof(CashReservationFailed)] = ["orders"],
    };

    public static readonly IReadOnlyDictionary<string, Type> Types = new[]
    {
        typeof(CustomerRegistered), typeof(KycStatusChanged), typeof(OrderPlaced), typeof(OrderCancelled),
        typeof(OrderExecuted), typeof(CashReserved), typeof(CashReservationFailed),
    }.ToDictionary(t => t.Name);

    public static readonly string[] Services = ["auth", "kyc", "cash", "orders"];
}

/// <summary>What goes on the wire: the event JSON plus its id (for de-duplication), type and tenant.</summary>
public sealed record EventEnvelope(Guid Id, string Type, string Tenant, DateTime OccurredAt, string Payload);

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
