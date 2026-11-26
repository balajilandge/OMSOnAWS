using System.Collections.Concurrent;
using System.Globalization;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;

namespace Oms.Notify.Api;

/// <summary>One SMS in the log. The number and body are stored masked (an OTP code never appears in the body).</summary>
public record SmsRecord(
    string Tenant, Guid Id, DateTime CreatedAt, string Purpose, string To, string Body, string Status,
    string Gateway, string? ProviderMessageId, string? Error, string? Reference, string? TestCode);

public record Contact(int CustomerId, string FullName, string Phone);

public interface INotifyStore
{
    /// <summary>Inbox: false if this message id was already processed.</summary>
    Task<bool> TryMarkProcessedAsync(Guid messageId, CancellationToken ct);
    Task UnmarkProcessedAsync(Guid messageId, CancellationToken ct);
    Task UpsertContactAsync(string tenant, Contact contact, CancellationToken ct);
    Task<Contact?> GetContactAsync(string tenant, int customerId, CancellationToken ct);
    Task SaveSmsAsync(SmsRecord sms, CancellationToken ct);
    Task<IReadOnlyList<SmsRecord>> RecentSmsAsync(string tenant, int take, CancellationToken ct);
}

/// <summary>Local development (single process).</summary>
public sealed class InMemoryNotifyStore : INotifyStore
{
    private readonly ConcurrentDictionary<Guid, byte> inbox = new();
    private readonly ConcurrentDictionary<(string, int), Contact> contacts = new();
    private readonly ConcurrentQueue<SmsRecord> sms = new();

    public Task<bool> TryMarkProcessedAsync(Guid id, CancellationToken ct) => Task.FromResult(inbox.TryAdd(id, 0));
    public Task UnmarkProcessedAsync(Guid id, CancellationToken ct) { inbox.TryRemove(id, out _); return Task.CompletedTask; }
    public Task UpsertContactAsync(string tenant, Contact c, CancellationToken ct) { contacts[(tenant, c.CustomerId)] = c; return Task.CompletedTask; }
    public Task<Contact?> GetContactAsync(string tenant, int id, CancellationToken ct) => Task.FromResult(contacts.GetValueOrDefault((tenant, id)));
    public Task SaveSmsAsync(SmsRecord r, CancellationToken ct) { sms.Enqueue(r); return Task.CompletedTask; }
    public Task<IReadOnlyList<SmsRecord>> RecentSmsAsync(string tenant, int take, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<SmsRecord>>(sms.Where(s => s.Tenant == tenant).OrderByDescending(s => s.CreatedAt).Take(take).ToList());
}

/// <summary>
/// AWS: one DynamoDB table (PK, SK), single-table design:
///   INBOX#{messageId} / -                  processed messages (TTL 14 days)
///   T#{tenant}#CONTACT / C#{customerId}    customer mobile numbers
///   T#{tenant}#SMS / {createdAt}#{id}      SMS log, newest first by sort key
/// </summary>
public sealed class DynamoNotifyStore(IAmazonDynamoDB db, IConfiguration config) : INotifyStore
{
    private readonly string table = config["Notify:Table"] is { Length: > 0 } t ? t : throw new InvalidOperationException("Notify:Table is not configured.");

    private static AttributeValue S(string v) => new() { S = v };
    private static string Ts(DateTime d) => d.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);

    public async Task<bool> TryMarkProcessedAsync(Guid id, CancellationToken ct)
    {
        try
        {
            await db.PutItemAsync(new PutItemRequest
            {
                TableName = table,
                Item = new() { ["PK"] = S($"INBOX#{id}"), ["SK"] = S("-"), ["ExpiresAt"] = new AttributeValue { N = DateTimeOffset.UtcNow.AddDays(14).ToUnixTimeSeconds().ToString() } },
                ConditionExpression = "attribute_not_exists(PK)",
            }, ct);
            return true;
        }
        catch (ConditionalCheckFailedException) { return false; }
    }

    public Task UnmarkProcessedAsync(Guid id, CancellationToken ct) =>
        db.DeleteItemAsync(new DeleteItemRequest { TableName = table, Key = new() { ["PK"] = S($"INBOX#{id}"), ["SK"] = S("-") } }, ct);

    public Task UpsertContactAsync(string tenant, Contact c, CancellationToken ct) =>
        db.PutItemAsync(new PutItemRequest
        {
            TableName = table,
            Item = new() { ["PK"] = S($"T#{tenant}#CONTACT"), ["SK"] = S($"C#{c.CustomerId:D8}"), ["CustomerId"] = new AttributeValue { N = c.CustomerId.ToString() },
                ["FullName"] = S(c.FullName), ["Phone"] = S(c.Phone), ["UpdatedAt"] = S(Ts(DateTime.UtcNow)) },
        }, ct);

    public async Task<Contact?> GetContactAsync(string tenant, int customerId, CancellationToken ct)
    {
        var r = await db.GetItemAsync(new GetItemRequest { TableName = table, Key = new() { ["PK"] = S($"T#{tenant}#CONTACT"), ["SK"] = S($"C#{customerId:D8}") } }, ct);
        return r.Item is { Count: > 0 } i ? new Contact(customerId, i["FullName"].S, i["Phone"].S) : null;
    }

    public Task SaveSmsAsync(SmsRecord r, CancellationToken ct)
    {
        var item = new Dictionary<string, AttributeValue>
        {
            ["PK"] = S($"T#{r.Tenant}#SMS"), ["SK"] = S($"{Ts(r.CreatedAt)}#{r.Id}"), ["Id"] = S(r.Id.ToString()), ["CreatedAt"] = S(Ts(r.CreatedAt)),
            ["Purpose"] = S(r.Purpose), ["To"] = S(r.To), ["Body"] = S(r.Body), ["Status"] = S(r.Status), ["Gateway"] = S(r.Gateway),
            ["ExpiresAt"] = new AttributeValue { N = DateTimeOffset.UtcNow.AddDays(90).ToUnixTimeSeconds().ToString() },
        };
        if (r.ProviderMessageId is not null) item["ProviderMessageId"] = S(r.ProviderMessageId);
        if (r.Error is not null) item["Error"] = S(r.Error);
        if (r.Reference is not null) item["Reference"] = S(r.Reference);
        if (r.TestCode is not null) item["TestCode"] = S(r.TestCode);
        return db.PutItemAsync(new PutItemRequest { TableName = table, Item = item }, ct);
    }

    public async Task<IReadOnlyList<SmsRecord>> RecentSmsAsync(string tenant, int take, CancellationToken ct)
    {
        var r = await db.QueryAsync(new QueryRequest
        {
            TableName = table,
            KeyConditionExpression = "PK = :pk",
            ExpressionAttributeValues = new() { [":pk"] = S($"T#{tenant}#SMS") },
            ScanIndexForward = false,
            Limit = take,
        }, ct);
        string? Opt(Dictionary<string, AttributeValue> i, string k) => i.TryGetValue(k, out var v) ? v.S : null;
        return (r.Items ?? []).Select(i => new SmsRecord(tenant, Guid.Parse(i["Id"].S), DateTime.Parse(i["CreatedAt"].S, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
            i["Purpose"].S, i["To"].S, i["Body"].S, i["Status"].S, i["Gateway"].S, Opt(i, "ProviderMessageId"), Opt(i, "Error"), Opt(i, "Reference"), Opt(i, "TestCode"))).ToList();
    }
}
