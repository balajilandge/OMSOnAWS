using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Options;
using Oms.Core.Tenancy;

namespace Oms.Chat.Api;

public class ChatOptions
{
    /// <summary>"Simulated" (default: rule-based, nothing leaves the system) or "Bedrock".</summary>
    public string Provider { get; set; } = "Simulated";
    /// <summary>Bedrock model or inference-profile id, e.g. us.anthropic.claude-haiku-5-5.</summary>
    public string ModelId { get; set; } = "";
    public string GuardrailId { get; set; } = "";
    public string GuardrailVersion { get; set; } = "";
    public string Store { get; set; } = "DynamoDb";
    public string Table { get; set; } = "";
    /// <summary>Service name → base URL the read-only tools call (the same API the portals use).</summary>
    public Dictionary<string, string> Services { get; set; } = [];
    public int MaxMessageLength { get; set; } = 1000;
    public int MessagesPer10Minutes { get; set; } = 30;
    public int RetentionDays { get; set; } = 30;
}

public record ToolDef(string Name, string Description);

/// <summary>The read-only things the assistant may look up. Each one calls the customer's own API with the customer's own token.</summary>
public static class ChatToolCatalog
{
    public static readonly ToolDef[] All =
    [
        new("get_cash_balance", "The customer's cash account: balance, cash held for orders and withdrawals, available cash, recent cash transactions and deposit/withdrawal requests."),
        new("get_orders", "The customer's most recent fund orders with side, fund, amount, units, price (NAV) and status, including why an order was rejected or failed."),
        new("get_portfolio", "The customer's fund holdings (units, price, market value) and total holdings value."),
        new("get_funds", "The funds the firm offers: code, name, category, current price (NAV), NAV date and minimum investment."),
        new("get_kyc_status", "The customer's account-opening (KYC) status and the reviewer's notes, if any."),
    ];

    public static readonly IReadOnlyDictionary<string, (string Service, string Path)> Routes = new Dictionary<string, (string, string)>
    {
        ["get_cash_balance"] = ("cash", "/api/cash/me"),
        ["get_orders"] = ("orders", "/api/orders/me"),
        ["get_portfolio"] = ("orders", "/api/orders/me/portfolio"),
        ["get_funds"] = ("orders", "/api/orders/funds"),
        ["get_kyc_status"] = ("kyc", "/api/kyc/me"),
    };
}

public interface IChatTools
{
    /// <summary>Runs a read-only lookup for the signed-in customer and returns compact JSON.</summary>
    Task<string> RunAsync(string tool, CancellationToken ct);
}

public sealed class HttpChatTools(HttpClient http, IOptions<ChatOptions> options, IHttpContextAccessor context, ITenantContext tenant, Oms.Core.RateLimiting.RateLimitOptions rateLimit) : IChatTools
{
    public async Task<string> RunAsync(string tool, CancellationToken ct)
    {
        if (!ChatToolCatalog.Routes.TryGetValue(tool, out var route)) return Error($"Unknown tool '{tool}'.");
        if (!options.Value.Services.TryGetValue(route.Service, out var baseUrl)) return Error($"The {route.Service} service is not configured.");
        var request = context.HttpContext!.Request;

        using var message = new HttpRequestMessage(HttpMethod.Get, baseUrl.TrimEnd('/') + route.Path);
        message.Headers.TryAddWithoutValidation("Authorization", request.Headers.Authorization.ToString());   // the customer's own token
        message.Headers.TryAddWithoutValidation(Tenants.Header, tenant.Tenant);
        // The lookup is the customer's own request: pass on their address so the rate limits count it against them,
        // not against this function's shared outbound address.
        message.Headers.TryAddWithoutValidation("X-Forwarded-For", Oms.Core.RateLimiting.RateLimiter.ClientIp(
            request.Headers["X-Forwarded-For"].FirstOrDefault(), context.HttpContext.Connection.RemoteIpAddress?.ToString(), rateLimit.ForwardedHops));
        using var response = await http.SendAsync(message, ct);
        var body = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode)
        {
            var title = TryTitle(body);
            return Error(response.StatusCode == System.Net.HttpStatusCode.Forbidden ? "Not allowed." : title ?? $"The lookup failed ({(int)response.StatusCode}).");
        }
        return Trim(tool, JsonNode.Parse(body)).ToJsonString();
    }

    private static string Error(string message) => new JsonObject { ["error"] = message }.ToJsonString();

    private static string? TryTitle(string body)
    {
        try { return JsonNode.Parse(body)?["title"]?.GetValue<string>(); } catch { return null; }
    }

    private static JsonNode Pick(JsonNode? node, params string[] fields)
    {
        var o = new JsonObject();
        foreach (var f in fields) if (node?[f] is { } v) o[f] = v.DeepClone();
        return o;
    }

    private static JsonArray PickAll(JsonNode? array, int take, params string[] fields)
    {
        var a = new JsonArray();
        foreach (var item in (array as JsonArray)?.Take(take) ?? []) a.Add(Pick(item, fields));
        return a;
    }

    /// <summary>Keeps only what the assistant needs, so personal data and noise stay out of the model.</summary>
    internal static JsonNode Trim(string tool, JsonNode? data) => tool switch
    {
        "get_cash_balance" => new JsonObject
        {
            ["account"] = Pick(data?["account"], "accountNumber", "currency", "balance", "reserved", "available"),
            ["recentTransactions"] = PickAll(data?["transactions"], 5, "type", "amount", "balanceAfter", "reference", "createdAt"),
            ["requests"] = PickAll(data?["requests"], 5, "type", "amount", "status", "notes", "createdAt"),
        },
        "get_orders" => PickAll(data, 10, "orderNumber", "side", "fundCode", "amount", "units", "nav", "status", "statusReason", "createdAt", "executedAt"),
        "get_portfolio" => new JsonObject
        {
            ["currency"] = data?["currency"]?.DeepClone(),
            ["holdingsValue"] = data?["holdingsValue"]?.DeepClone(),
            ["holdings"] = PickAll(data?["holdings"], 20, "fundCode", "fundName", "units", "nav", "navDate", "marketValue"),
        },
        "get_funds" => PickAll(data, 20, "code", "name", "category", "currency", "nav", "navDate", "minInvestment"),
        "get_kyc_status" => new JsonObject
        {
            ["kycStatus"] = data?["kycStatus"]?.DeepClone(),
            ["application"] = Pick(data?["application"], "status", "reviewNotes", "submittedAt", "reviewedAt"),
        },
        _ => data ?? new JsonObject(),
    };
}
