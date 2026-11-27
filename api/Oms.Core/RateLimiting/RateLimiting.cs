using System.Collections.Concurrent;
using System.Globalization;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Oms.Core.RateLimiting;

public class RateLimitOptions
{
    /// <summary>Off = nothing counted. Log = counted and logged but never blocked (first rollout). Enforce = 429.</summary>
    public string Mode { get; set; } = "Off";
    /// <summary>Memory (one process, local development) or DynamoDb (shared by every Lambda copy and service).</summary>
    public string Store { get; set; } = "Memory";
    public string Table { get; set; } = "";
    /// <summary>Optional DynamoDB endpoint URL (the VPC interface endpoint for Lambdas without internet access).</summary>
    public string Endpoint { get; set; } = "";

    // Requests per minute. Test values are set in the stack parameters; raise them for real traffic.
    public int IpPerMinute { get; set; } = 100;
    public int TenantPerMinute { get; set; } = 100;
    public int UserWritesPerMinute { get; set; } = 10;
    public int UserReadsPerMinute { get; set; } = 120;

    /// <summary>
    /// Which entry of X-Forwarded-For, counted from the right, is the caller. CloudFront appends the viewer's address and
    /// API Gateway appends CloudFront's, so on AWS it is 2. Entries further left are supplied by the client and not trusted.
    /// With 0 (local) the connection address is used.
    /// </summary>
    public int ForwardedHops { get; set; }

    public bool Enabled => !string.Equals(Mode, "Off", StringComparison.OrdinalIgnoreCase);
    public bool Enforce => string.Equals(Mode, "Enforce", StringComparison.OrdinalIgnoreCase);
}

/// <summary>Counts requests per key per fixed one-minute window.</summary>
public interface IRateLimitStore
{
    /// <summary>Adds one to the key's counter for the window and returns the new count.</summary>
    Task<long> IncrementAsync(string key, long window, CancellationToken ct);
}

public sealed class InMemoryRateLimitStore : IRateLimitStore
{
    private readonly ConcurrentDictionary<(string, long), long> counters = new();

    public Task<long> IncrementAsync(string key, long window, CancellationToken ct)
    {
        foreach (var old in counters.Keys.Where(k => k.Item2 < window - 1)) counters.TryRemove(old, out _);
        return Task.FromResult(counters.AddOrUpdate((key, window), 1, (_, n) => n + 1));
    }
}

/// <summary>
/// One DynamoDB item per key and minute, increased atomically, so the count is exact across every copy of every service.
/// Items expire through the table's time-to-live (ExpiresAt).
/// </summary>
public sealed class DynamoRateLimitStore(IAmazonDynamoDB db, RateLimitOptions options) : IRateLimitStore
{
    public async Task<long> IncrementAsync(string key, long window, CancellationToken ct)
    {
        var expires = (window + 2) * 60;
        using var _ = OpenTelemetry.SuppressInstrumentationScope.Begin();   // counter calls would only add noise to every X-Ray trace
        var r = await db.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = options.Table,
            Key = new Dictionary<string, AttributeValue> { ["PK"] = new() { S = $"{key}#{window}" } },
            UpdateExpression = "ADD #c :one SET ExpiresAt = :exp",
            ExpressionAttributeNames = new Dictionary<string, string> { ["#c"] = "Count" },
            ExpressionAttributeValues = new Dictionary<string, AttributeValue>
            {
                [":one"] = new() { N = "1" },
                [":exp"] = new() { N = expires.ToString(CultureInfo.InvariantCulture) },
            },
            ReturnValues = ReturnValue.UPDATED_NEW,
        }, ct);
        return long.Parse(r.Attributes["Count"].N, CultureInfo.InvariantCulture);
    }
}

public record RateLimitDecision(bool Exceeded, string? Scope, int Limit, int RetryAfterSeconds)
{
    public static readonly RateLimitDecision Allowed = new(false, null, 0, 0);
}

/// <summary>
/// Applies the three limits to a request: per IP, per tenant and per signed-in user (writes and reads counted separately).
/// The IP check runs first and a rejected request stops there, so a flood cannot use up other callers' allowance.
/// If the counter store is unreachable the request is allowed (availability over strictness) and a warning is logged.
/// </summary>
public sealed class RateLimiter(IRateLimitStore store, RateLimitOptions options, ILogger<RateLimiter> log)
{
    public RateLimitOptions Options => options;

    public async Task<RateLimitDecision> CheckAsync(string ip, string? tenant, string? userId, bool isWrite, DateTimeOffset now, CancellationToken ct)
    {
        var window = now.ToUnixTimeSeconds() / 60;
        var retry = (int)Math.Max(1, 60 - now.ToUnixTimeSeconds() % 60);
        try
        {
            var n = await store.IncrementAsync($"ip#{ip}", window, ct);
            if (n > options.IpPerMinute) return new(true, "ip", options.IpPerMinute, retry);

            if (tenant is not null)
            {
                n = await store.IncrementAsync($"tenant#{tenant}", window, ct);
                if (n > options.TenantPerMinute) return new(true, "tenant", options.TenantPerMinute, retry);
            }
            if (tenant is not null && userId is not null)
            {
                var limit = isWrite ? options.UserWritesPerMinute : options.UserReadsPerMinute;
                n = await store.IncrementAsync($"user#{tenant}#{userId}#{(isWrite ? "w" : "r")}", window, ct);
                if (n > limit) return new(true, isWrite ? "user-write" : "user-read", limit, retry);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogWarning(ex, "Rate limit counters unavailable; allowing the request");
        }
        return RateLimitDecision.Allowed;
    }

    /// <summary>The caller's address: the trusted entry of X-Forwarded-For (see <see cref="RateLimitOptions.ForwardedHops"/>), else the connection address.</summary>
    public static string ClientIp(string? forwardedFor, string? remote, int hops)
    {
        if (hops > 0 && !string.IsNullOrWhiteSpace(forwardedFor))
        {
            var parts = forwardedFor.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length > 0) return parts[Math.Max(0, parts.Length - hops)];
        }
        return string.IsNullOrEmpty(remote) ? "unknown" : remote;
    }
}

public static class RateLimitingExtensions
{
    public static IServiceCollection AddOmsRateLimiting(this IServiceCollection services, IConfiguration config)
    {
        var options = config.GetSection("RateLimit").Get<RateLimitOptions>() ?? new RateLimitOptions();
        services.AddSingleton(options);
        if (string.Equals(options.Store, "DynamoDb", StringComparison.OrdinalIgnoreCase))
        {
            services.AddSingleton<IAmazonDynamoDB>(_ => string.IsNullOrEmpty(options.Endpoint)
                ? new AmazonDynamoDBClient()
                : new AmazonDynamoDBClient(new AmazonDynamoDBConfig
                {
                    ServiceURL = options.Endpoint,
                    AuthenticationRegion = Environment.GetEnvironmentVariable("AWS_REGION") ?? "us-east-1",
                }));
            services.AddSingleton<IRateLimitStore, DynamoRateLimitStore>();
        }
        else services.AddSingleton<IRateLimitStore, InMemoryRateLimitStore>();
        services.AddSingleton<RateLimiter>();
        return services;
    }
}
