using System.Collections.Concurrent;
using System.Globalization;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using Microsoft.Extensions.Options;

namespace Oms.Chat.Api;

public record TicketTurn(string Role, string Text, DateTime At);

/// <summary>A request for a person (handoff). Holds a snapshot of the conversation so the adviser has context.</summary>
public record ChatTicket(string Tenant, Guid Id, string Reference, int CustomerId, string CustomerName, Guid? ConversationId,
    string? Note, DateTime CreatedAt, string Status, IReadOnlyList<TicketTurn> Transcript);

public interface IChatStore
{
    /// <summary>The customer who owns the conversation, or null if it doesn't exist.</summary>
    Task<int?> GetOwnerAsync(string tenant, Guid conversationId, CancellationToken ct);
    Task AppendAsync(string tenant, int customerId, Guid conversationId, ChatTurn turn, CancellationToken ct);
    Task<IReadOnlyList<ChatTurn>> GetAsync(string tenant, Guid conversationId, int take, CancellationToken ct);
    /// <summary>Counts a message in the current 10-minute window and returns the new count (rate limiting).</summary>
    Task<int> CountMessageAsync(string tenant, int customerId, CancellationToken ct);
    Task SaveTicketAsync(ChatTicket ticket, CancellationToken ct);
    Task<IReadOnlyList<ChatTicket>> ListTicketsAsync(string tenant, int take, CancellationToken ct);
}

/// <summary>Local development (single process).</summary>
public sealed class InMemoryChatStore : IChatStore
{
    private readonly ConcurrentDictionary<(string, Guid), List<(int Customer, ChatTurn Turn)>> conversations = new();
    private readonly ConcurrentDictionary<(string, int, long), int> rate = new();
    private readonly ConcurrentQueue<ChatTicket> tickets = new();

    public Task<int?> GetOwnerAsync(string tenant, Guid id, CancellationToken ct) =>
        Task.FromResult<int?>(conversations.TryGetValue((tenant, id), out var l) && l.Count > 0 ? l[0].Customer : null);

    public Task AppendAsync(string tenant, int customerId, Guid id, ChatTurn turn, CancellationToken ct)
    {
        var list = conversations.GetOrAdd((tenant, id), _ => []);
        lock (list) list.Add((customerId, turn));
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<ChatTurn>> GetAsync(string tenant, Guid id, int take, CancellationToken ct)
    {
        if (!conversations.TryGetValue((tenant, id), out var list)) return Task.FromResult<IReadOnlyList<ChatTurn>>([]);
        lock (list) return Task.FromResult<IReadOnlyList<ChatTurn>>(list.Select(x => x.Turn).TakeLast(take).ToList());
    }

    public Task<int> CountMessageAsync(string tenant, int customerId, CancellationToken ct) =>
        Task.FromResult(rate.AddOrUpdate((tenant, customerId, DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 600), 1, (_, n) => n + 1));

    public Task SaveTicketAsync(ChatTicket t, CancellationToken ct) { tickets.Enqueue(t); return Task.CompletedTask; }

    public Task<IReadOnlyList<ChatTicket>> ListTicketsAsync(string tenant, int take, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<ChatTicket>>(tickets.Where(t => t.Tenant == tenant).OrderByDescending(t => t.CreatedAt).Take(take).ToList());
}

/// <summary>
/// AWS: one DynamoDB table (PK, SK), items expire with TTL (ExpiresAt):
///   T#{tenant}#CONV#{conversationId} / {time}     the messages of one conversation (with the owning CustomerId)
///   T#{tenant}#RATE#{customerId}     / {window}   message counter per 10-minute window
///   T#{tenant}#TICKET                / {time}#{id} handoff requests, newest first
/// </summary>
public sealed class DynamoChatStore(IAmazonDynamoDB db, IOptions<ChatOptions> options) : IChatStore
{
    private string Table => options.Value.Table is { Length: > 0 } t ? t : throw new InvalidOperationException("Chat:Table is not configured.");
    private long Expires(int days) => DateTimeOffset.UtcNow.AddDays(days).ToUnixTimeSeconds();
    private static AttributeValue S(string v) => new() { S = v };
    private static AttributeValue N(long v) => new() { N = v.ToString(CultureInfo.InvariantCulture) };
    private static string Ts(DateTime d) => d.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);
    private static string ConvKey(string tenant, Guid id) => $"T#{tenant}#CONV#{id}";

    public async Task<int?> GetOwnerAsync(string tenant, Guid id, CancellationToken ct)
    {
        var r = await db.QueryAsync(new QueryRequest
        {
            TableName = Table, KeyConditionExpression = "PK = :pk", Limit = 1,
            ExpressionAttributeValues = new() { [":pk"] = S(ConvKey(tenant, id)) },
        }, ct);
        return r.Items.Count == 0 ? null : int.Parse(r.Items[0]["CustomerId"].N, CultureInfo.InvariantCulture);
    }

    public Task AppendAsync(string tenant, int customerId, Guid id, ChatTurn turn, CancellationToken ct) =>
        db.PutItemAsync(new PutItemRequest
        {
            TableName = Table,
            Item = new()
            {
                ["PK"] = S(ConvKey(tenant, id)), ["SK"] = S($"{Ts(turn.At)}#{Guid.NewGuid():N}"), ["CustomerId"] = N(customerId),
                ["Role"] = S(turn.Role), ["Text"] = S(turn.Text), ["At"] = S(Ts(turn.At)), ["ExpiresAt"] = N(Expires(options.Value.RetentionDays)),
            },
        }, ct);

    public async Task<IReadOnlyList<ChatTurn>> GetAsync(string tenant, Guid id, int take, CancellationToken ct)
    {
        var r = await db.QueryAsync(new QueryRequest
        {
            TableName = Table, KeyConditionExpression = "PK = :pk", ScanIndexForward = false, Limit = take,
            ExpressionAttributeValues = new() { [":pk"] = S(ConvKey(tenant, id)) },
        }, ct);
        return r.Items.Select(i => new ChatTurn(i["Role"].S, i["Text"].S, DateTime.Parse(i["At"].S, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind))).Reverse().ToList();
    }

    public async Task<int> CountMessageAsync(string tenant, int customerId, CancellationToken ct)
    {
        var window = DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 600;
        var r = await db.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = Table,
            Key = new() { ["PK"] = S($"T#{tenant}#RATE#{customerId}"), ["SK"] = S(window.ToString(CultureInfo.InvariantCulture)) },
            UpdateExpression = "ADD Messages :one SET ExpiresAt = :exp",
            ExpressionAttributeValues = new() { [":one"] = N(1), [":exp"] = N(Expires(1)) },
            ReturnValues = ReturnValue.UPDATED_NEW,
        }, ct);
        return int.Parse(r.Attributes["Messages"].N, CultureInfo.InvariantCulture);
    }

    public Task SaveTicketAsync(ChatTicket t, CancellationToken ct) =>
        db.PutItemAsync(new PutItemRequest
        {
            TableName = Table,
            Item = new()
            {
                ["PK"] = S($"T#{t.Tenant}#TICKET"), ["SK"] = S($"{Ts(t.CreatedAt)}#{t.Id:N}"), ["Id"] = S(t.Id.ToString()), ["Reference"] = S(t.Reference),
                ["CustomerId"] = N(t.CustomerId), ["CustomerName"] = S(t.CustomerName), ["CreatedAt"] = S(Ts(t.CreatedAt)), ["Status"] = S(t.Status),
                ["Note"] = S(t.Note ?? ""), ["ConversationId"] = S(t.ConversationId?.ToString() ?? ""),
                ["Transcript"] = S(System.Text.Json.JsonSerializer.Serialize(t.Transcript)), ["ExpiresAt"] = N(Expires(options.Value.RetentionDays * 3)),
            },
        }, ct);

    public async Task<IReadOnlyList<ChatTicket>> ListTicketsAsync(string tenant, int take, CancellationToken ct)
    {
        var r = await db.QueryAsync(new QueryRequest
        {
            TableName = Table, KeyConditionExpression = "PK = :pk", ScanIndexForward = false, Limit = take,
            ExpressionAttributeValues = new() { [":pk"] = S($"T#{tenant}#TICKET") },
        }, ct);
        return r.Items.Select(i => new ChatTicket(tenant, Guid.Parse(i["Id"].S), i["Reference"].S, int.Parse(i["CustomerId"].N, CultureInfo.InvariantCulture),
            i["CustomerName"].S, Guid.TryParse(i["ConversationId"].S, out var cid) ? cid : null, i["Note"].S is { Length: > 0 } n ? n : null,
            DateTime.Parse(i["CreatedAt"].S, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind), i["Status"].S,
            System.Text.Json.JsonSerializer.Deserialize<List<TicketTurn>>(i["Transcript"].S) ?? [])).ToList();
    }
}
