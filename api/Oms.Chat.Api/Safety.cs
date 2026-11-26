using System.Text.RegularExpressions;
using Oms.Core.Tenancy;

namespace Oms.Chat.Api;

/// <summary>Masks personal data in what customers type, before it is stored or sent to a model.</summary>
public static partial class PiiMasker
{
    [GeneratedRegex(@"[A-Za-z0-9._%+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,}")] private static partial Regex Email();
    [GeneratedRegex(@"\b[A-Za-z]{2}\d{2}[A-Za-z0-9]{11,30}\b")] private static partial Regex Iban();
    [GeneratedRegex(@"\+\d[\d\s\-]{8,16}\d")] private static partial Regex Phone();
    [GeneratedRegex(@"\b\d{9,19}\b")] private static partial Regex LongNumber();

    public static string Mask(string text)
    {
        text = Email().Replace(text, "[email]");
        text = Iban().Replace(text, "[IBAN]");
        text = Phone().Replace(text, "[phone]");
        return LongNumber().Replace(text, "[number]");
    }
}

/// <summary>
/// Deterministic first line of defence: personalised investment advice is never given by the chatbot (that belongs to
/// the robo advisor with its suitability checks and customer confirmation). On AWS, Bedrock Guardrails is the second line.
/// </summary>
public static partial class ChatPolicy
{
    [GeneratedRegex(@"\bshould i (buy|sell|invest|put|move|switch|hold|add|withdraw)\b|\b(recommend|suggest|advise)\b.{0,30}\b(fund|funds|investment|investments|portfolio)\b|\b(best|top|better|safest|highest)\b.{0,25}\b(fund|funds|investment|investments|return)\b|\bwhere (should|can|do) i (invest|put)\b|\bgood time to (buy|sell|invest)\b|\bhow much should i (invest|put|buy|sell)\b|\bwhich (fund|funds|investment|investments) (should|would|is (the )?best|is better|are (the )?best)\b",
        RegexOptions.IgnoreCase)]
    private static partial Regex Advice();

    [GeneratedRegex(@"\b(human|agent|representative|real person|someone|operator|call me|complain|complaint|speak to|talk to)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Handoff();

    [GeneratedRegex(@"^\s*(how (do|can|long|does|would)|when (will|does|do|can)|why |what happens|where (do|can)|can i |do i |is it possible)", RegexOptions.IgnoreCase)]
    private static partial Regex ProcessQuestion();

    /// <summary>"How do I…", "when will…": a question about how things work, best answered from the FAQ.</summary>
    public static bool IsProcessQuestion(string text) => ProcessQuestion().IsMatch(text);

    public static bool IsPersonalAdviceRequest(string text) => Advice().IsMatch(text);
    public static bool WantsHuman(string text) => Handoff().IsMatch(text);

    public static string AdviceRefusal(string tenantName) =>
        $"I can explain how {tenantName} works and show your own balances, orders and funds, but I can't give personal investment advice " +
        "or tell you what to buy or sell. For a recommendation that fits your risk profile, please use the investment advisor or speak to one of our advisers. " +
        "I can raise a request for an adviser to contact you if you'd like.";
}

public record FaqEntry(string[] Keywords, string Answer);

/// <summary>
/// Per-tenant answers to common questions. Small enough to hold in code and in the model prompt for now; a Bedrock
/// Knowledge Base over each tenant's real fund documents can replace it later.
/// </summary>
public static class Knowledge
{
    public static IReadOnlyList<FaqEntry> For(string tenant)
    {
        var name = Tenants.Find(tenant)?.Name ?? "the firm";
        return
        [
            new(["deposit", "add cash", "add money", "fund my account", "top up", "transfer in"],
                "To add cash, transfer the money to your bank account at ANB, then open Cash and choose Notify a deposit. Enter the amount and the bank transfer reference. " +
                $"{name} matches deposits to the ANB statement about every 30 minutes, and the cash then appears in your account."),
            new(["withdraw", "withdrawal", "take out", "cash out", "payout"],
                "To withdraw, open Cash and choose Request a withdrawal. Enter the amount and your IBAN. The amount is set aside immediately and paid out about every 30 minutes."),
            new(["how long", "when will", "execute", "executed", "execution", "nav", "price", "pending"],
                "A buy order first waits a moment while your cash is reserved, then stays Pending until the next price (NAV) update, which runs about every hour. " +
                "It is then executed at that NAV. A sell order is executed at the same update and the proceeds are credited to your cash."),
            new(["cancel"],
                "You can cancel an order that hasn't been executed yet: open Orders and choose Cancel. Any cash held for a buy order is released."),
            new(["kyc", "verify", "verification", "account opening", "approve", "approval"],
                $"To open an account you complete your details in the {name} account-opening portal. Our compliance team reviews them, and once approved you can add cash and trade. " +
                "You can follow the status on the application status page."),
            new(["sign in", "login", "log in", "otp", "code", "sms", "password"],
                "You sign in with your password and a 6-digit code sent by SMS to your verified mobile number. The code is valid for 5 minutes. " +
                "If it doesn't arrive, wait a minute and request a new one. Never share the code with anyone, including us."),
            new(["minimum", "min investment", "smallest"],
                "Each fund has a minimum investment, shown on the Funds page next to its price."),
            new(["rejected", "failed", "declined", "insufficient"],
                "A buy order is rejected when there isn't enough available cash to cover it. The reason is shown next to the order. " +
                "If an order could not be settled, it is reversed automatically and you'll receive an SMS."),
        ];
    }

    public static FaqEntry? Best(string tenant, string text)
    {
        var lower = text.ToLowerInvariant();
        return For(tenant)
            .Select(e => (Entry: e, Score: e.Keywords.Count(k => lower.Contains(k))))
            .Where(x => x.Score > 0)
            .OrderByDescending(x => x.Score)
            .Select(x => x.Entry)
            .FirstOrDefault();
    }

    /// <summary>The FAQ as text for the model's system prompt.</summary>
    public static string AsPrompt(string tenant) => string.Join("\n", For(tenant).Select(e => $"- {e.Answer}"));
}
