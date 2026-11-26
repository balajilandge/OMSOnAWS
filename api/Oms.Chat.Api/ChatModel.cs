using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Amazon.BedrockRuntime;
using Amazon.BedrockRuntime.Model;
using Amazon.Runtime.Documents;
using Microsoft.Extensions.Options;

namespace Oms.Chat.Api;

public record ChatTurn(string Role, string Text, DateTime At);

public record ChatContext(string Tenant, string TenantName, string CustomerName, IReadOnlyList<ChatTurn> History, string UserMessage, IChatTools Tools);

public record ChatReply(string Text, IReadOnlyList<string> ToolsUsed, bool Blocked, bool SuggestHandoff);

public interface IChatModel
{
    string Name { get; }
    Task<ChatReply> ReplyAsync(ChatContext context, CancellationToken ct);
}

/// <summary>
/// Placeholder model for local development and for AWS until Bedrock is switched on (Chat:Provider=Bedrock): answers from
/// the FAQ, looks things up with the same read-only tools, and never gives advice. Nothing leaves the system.
/// </summary>
public sealed class SimulatedChatModel : IChatModel
{
    public string Name => "Simulated";

    public async Task<ChatReply> ReplyAsync(ChatContext c, CancellationToken ct)
    {
        var text = c.UserMessage.ToLowerInvariant();
        var used = new List<string>();

        async Task<JsonNode?> Tool(string name)
        {
            used.Add(name);
            return JsonNode.Parse(await c.Tools.RunAsync(name, ct));
        }

        static string N(JsonNode? n, string fmt = "N2") => n is null ? "-" : decimal.Parse(n.ToString(), CultureInfo.InvariantCulture).ToString(fmt, CultureInfo.InvariantCulture);

        if (ChatPolicy.WantsHuman(text))
            return new ChatReply("I can raise a request for one of our advisers to contact you. Choose \"Talk to a person\" below and add a short note if you like.", used, false, true);

        // "How do I…" / "when will…" are about how things work: answer from the FAQ before any lookup.
        if (ChatPolicy.IsProcessQuestion(c.UserMessage) && Knowledge.Best(c.Tenant, c.UserMessage) is { } howTo)
            return new ChatReply(howTo.Answer, used, false, false);

        if (Has(text, "balance", "how much cash", "cash do i have", "available cash", "my cash", "money do i have"))
        {
            var d = await Tool("get_cash_balance");
            if (d?["error"] is { } e) return Failed(e, used);
            var a = d?["account"];
            return new ChatReply($"Your cash balance is {N(a?["balance"])} {a?["currency"]}. {N(a?["reserved"])} is set aside for pending orders or withdrawals, so {N(a?["available"])} is available to invest.", used, false, false);
        }
        if (Has(text, "portfolio", "holding", "holdings", "what do i own", "my funds", "how much do i have invested", "invested"))
        {
            var p = await Tool("get_portfolio");
            if (p?["error"] is { } e) return Failed(e, used);
            var rows = (p?["holdings"] as JsonArray ?? []).Select(h => $"- {h?["fundCode"]}: {N(h?["units"], "N4")} units at {N(h?["nav"], "N4")} = {N(h?["marketValue"])}").ToList();
            return new ChatReply(rows.Count == 0
                ? "You don't hold any funds yet."
                : $"Your holdings are worth {N(p?["holdingsValue"])} {p?["currency"]} in total:\n{string.Join("\n", rows)}", used, false, false);
        }
        if (Has(text, "order", "orders", "trade", "my buy", "my sell", "status of"))
        {
            var o = await Tool("get_orders");
            if (o is JsonObject err && err["error"] is { } e) return Failed(e, used);
            var list = (o as JsonArray ?? []).Take(5).Select(x =>
                $"- {x?["orderNumber"]}: {x?["side"]} {x?["fundCode"]}, {x?["status"]}{(x?["statusReason"] is { } r && !string.IsNullOrEmpty(r.ToString()) ? $" ({r})" : "")}").ToList();
            return new ChatReply(list.Count == 0 ? "You haven't placed any orders yet." : $"Your latest orders:\n{string.Join("\n", list)}", used, false, false);
        }
        if (Has(text, "kyc", "account opening", "application status", "am i approved", "verified"))
        {
            var k = await Tool("get_kyc_status");
            if (k?["error"] is { } e) return Failed(e, used);
            var notes = k?["application"]?["reviewNotes"]?.ToString();
            return new ChatReply($"Your account-opening status is {k?["kycStatus"]}.{(string.IsNullOrEmpty(notes) ? "" : $" Reviewer note: {notes}")}", used, false, false);
        }
        if (Has(text, "list the funds", "which funds do you offer", "available funds", "what funds", "fund prices", "what is the nav", "nav of", "funds do you have"))
        {
            var f = await Tool("get_funds");
            if (f is JsonObject err && err["error"] is { } e) return Failed(e, used);
            var rows = (f as JsonArray ?? []).Select(x => $"- {x?["code"]} {x?["name"]}: NAV {N(x?["nav"], "N4")}, minimum {N(x?["minInvestment"])}").ToList();
            return new ChatReply($"The funds on offer:\n{string.Join("\n", rows)}", used, false, false);
        }

        if (Knowledge.Best(c.Tenant, c.UserMessage) is { } faq) return new ChatReply(faq.Answer, used, false, false);
        if (Has(text, "hello", "hi ", "hey", "good morning", "good evening") || text.Trim() is "hi" or "hey")
            return new ChatReply($"Hello {c.CustomerName}! I can show your balance, orders, portfolio and fund prices, and explain how deposits, withdrawals and orders work. What would you like to know?", used, false, false);

        return new ChatReply("I'm not sure I can help with that. I can show your balance, orders, portfolio or fund prices, and explain deposits, withdrawals and orders. If you'd like to speak to a person, I can raise a request.", used, false, true);
    }

    private static bool Has(string text, params string[] keys) => keys.Any(text.Contains);
    private static ChatReply Failed(JsonNode e, List<string> used) => new($"I couldn't look that up right now ({e}). Please try again, or I can raise a request for an adviser.", used, false, true);
}

/// <summary>
/// Amazon Bedrock (Claude) through the Converse API with tool use. The model gets the tenant's FAQ and the read-only
/// tools, and a Bedrock Guardrail (personal advice and personal data) is applied to every turn.
/// </summary>
public sealed class BedrockChatModel(IAmazonBedrockRuntime bedrock, IOptions<ChatOptions> options, ILogger<BedrockChatModel> log) : IChatModel
{
    private const int MaxToolRounds = 4;
    public string Name => "Bedrock";

    public async Task<ChatReply> ReplyAsync(ChatContext c, CancellationToken ct)
    {
        var o = options.Value;
        if (string.IsNullOrEmpty(o.ModelId)) throw new InvalidOperationException("Chat:ModelId is not configured.");

        var messages = new List<Message>();
        foreach (var t in c.History.TakeLast(12))
            messages.Add(new Message { Role = t.Role == "user" ? ConversationRole.User : ConversationRole.Assistant, Content = [new ContentBlock { Text = t.Text }] });
        messages.Add(new Message { Role = ConversationRole.User, Content = [new ContentBlock { Text = c.UserMessage }] });

        var request = new ConverseRequest
        {
            ModelId = o.ModelId,
            System = [new SystemContentBlock { Text = SystemPrompt(c) }],
            InferenceConfig = new InferenceConfiguration { MaxTokens = 700, Temperature = 0.2f },
            ToolConfig = new ToolConfiguration { Tools = ChatToolCatalog.All.Select(ToTool).ToList() },
            Messages = messages,
        };
        if (!string.IsNullOrEmpty(o.GuardrailId))
            request.GuardrailConfig = new GuardrailConfiguration { GuardrailIdentifier = o.GuardrailId, GuardrailVersion = string.IsNullOrEmpty(o.GuardrailVersion) ? "DRAFT" : o.GuardrailVersion };

        var used = new List<string>();
        for (var round = 0; round <= MaxToolRounds; round++)
        {
            var response = await bedrock.ConverseAsync(request, ct);
            var assistant = response.Output.Message;

            if (response.StopReason == StopReason.Guardrail_intervened)
                return new ChatReply(ChatPolicy.AdviceRefusal(c.TenantName), used, true, true);

            if (response.StopReason != StopReason.Tool_use)
            {
                var text = string.Join("\n", assistant.Content.Where(b => b.Text is not null).Select(b => b.Text)).Trim();
                if (text.Length == 0) text = "Sorry, I couldn't put an answer together. Would you like me to raise a request for an adviser?";
                return new ChatReply(text, used, false, false);
            }

            messages.Add(assistant);
            var results = new List<ContentBlock>();
            foreach (var block in assistant.Content.Where(b => b.ToolUse is not null))
            {
                var tool = block.ToolUse;
                used.Add(tool.Name);
                string json;
                try { json = await c.Tools.RunAsync(tool.Name, ct); }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    log.LogWarning(ex, "Tool {Tool} failed", tool.Name);
                    json = new JsonObject { ["error"] = "The lookup failed." }.ToJsonString();
                }
                results.Add(new ContentBlock { ToolResult = new ToolResultBlock { ToolUseId = tool.ToolUseId, Content = [new ToolResultContentBlock { Text = json }] } });
            }
            messages.Add(new Message { Role = ConversationRole.User, Content = results });
        }
        return new ChatReply("I couldn't finish looking that up. Would you like me to raise a request for an adviser?", used, false, true);
    }

    private static Tool ToTool(ToolDef t) => new()
    {
        ToolSpec = new ToolSpecification
        {
            Name = t.Name,
            Description = t.Description,
            InputSchema = new ToolInputSchema { Json = new Document(new Dictionary<string, Document> { ["type"] = "object", ["properties"] = new Document(new Dictionary<string, Document>()) }) },
        },
    };

    private static string SystemPrompt(ChatContext c) => $"""
        You are the customer-service assistant of {c.TenantName}, an investment platform for fund investing in Saudi Arabia. You are talking to {c.CustomerName}, a customer.
        Today is {DateTime.UtcNow:yyyy-MM-dd}.

        Rules:
        - Answer in the customer's language (English or Arabic). Keep answers short and clear.
        - For balances, orders, holdings, KYC status or fund prices, use the tools. Never guess numbers. Only report what the tools return, for this customer.
        - NEVER give personal investment advice: do not recommend, rank or compare funds for the customer, say what to buy, sell or hold, or predict returns. You may explain how funds, orders, NAV and fees work in general. If asked for advice, politely decline and offer a request for an adviser.
        - You cannot place, change or cancel orders, move money or change account details. Tell the customer which screen to use.
        - Never ask for or repeat passwords, one-time codes, full ID numbers, card numbers or full IBANs.
        - Use only the facts below for how the platform works. If you don't know, say so and offer to raise a request for a person.

        How the platform works:
        {Knowledge.AsPrompt(c.Tenant)}
        """;
}
