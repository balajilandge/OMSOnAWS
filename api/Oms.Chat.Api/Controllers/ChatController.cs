using System.ComponentModel.DataAnnotations;
using System.Diagnostics;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Oms.Core.Domain;
using Oms.Core.Tenancy;
using Oms.ServiceDefaults;

namespace Oms.Chat.Api.Controllers;

public record SendMessageRequest(Guid? ConversationId, [Required, MaxLength(4000)] string Message);
public record ChatReplyDto(Guid ConversationId, string Reply, IReadOnlyList<string> ToolsUsed, bool Blocked, bool SuggestHandoff, string Model);
public record ChatTurnDto(string Role, string Text, DateTime At);
public record HandoffRequest(Guid? ConversationId, [MaxLength(500)] string? Note);
public record HandoffDto(string Reference, DateTime CreatedAt);
public record TicketDto(Guid Id, string Reference, int CustomerId, string CustomerName, string? Note, DateTime CreatedAt, string Status, IReadOnlyList<TicketTurn> Transcript);

/// <summary>
/// Customer assistant. The customer's own token and tenant apply to every request, and the assistant's lookups call the
/// customer's own APIs, so it can only ever see that customer's data. It never gives personal investment advice.
/// </summary>
[ApiController]
[Route("api/chat")]
public class ChatController(IChatModel model, IChatStore store, IChatTools tools, ITenantContext tenant, IOptions<ChatOptions> options) : ControllerBase
{
    private TenantInfo Tenant => Tenants.Find(tenant.Tenant)!;

    [HttpPost("messages"), Authorize(Policies.Customer)]
    public async Task<ActionResult<ChatReplyDto>> Send(SendMessageRequest req, CancellationToken ct)
    {
        var o = options.Value;
        var customerId = User.CustomerId();
        var message = req.Message.Trim();
        if (message.Length == 0) throw new BusinessRuleException("Type a message.");
        if (message.Length > o.MaxMessageLength) throw new BusinessRuleException($"Please keep your message under {o.MaxMessageLength} characters.");

        if (await store.CountMessageAsync(Tenant.Code, customerId, ct) > o.MessagesPer10Minutes)
            return StatusCode(StatusCodes.Status429TooManyRequests, new ProblemDetails { Status = 429, Title = "You're sending messages very quickly. Please wait a few minutes." });

        var conversationId = req.ConversationId ?? Guid.NewGuid();
        if (await store.GetOwnerAsync(Tenant.Code, conversationId, ct) is { } owner && owner != customerId) return NotFound();

        var masked = PiiMasker.Mask(message);   // personal data never reaches the store or the model
        var history = await store.GetAsync(Tenant.Code, conversationId, 20, ct);
        await store.AppendAsync(Tenant.Code, customerId, conversationId, new ChatTurn("user", masked, DateTime.UtcNow), ct);

        ChatReply reply;
        if (ChatPolicy.IsPersonalAdviceRequest(masked))
            reply = new ChatReply(ChatPolicy.AdviceRefusal(Tenant.Name), [], Blocked: true, SuggestHandoff: true);
        else
        {
            var context = new ChatContext(Tenant.Code, Tenant.Name, FirstName(User.FindFirstValue(OmsClaims.Name)), history, masked, tools);
            try { reply = await model.ReplyAsync(context, ct); }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                HttpContext.RequestServices.GetRequiredService<ILogger<ChatController>>().LogError(ex, "Chat model failed");
                reply = new ChatReply("Sorry, I'm having trouble right now. Please try again in a moment, or I can raise a request for an adviser.", [], false, true);
            }
        }

        await store.AppendAsync(Tenant.Code, customerId, conversationId, new ChatTurn("assistant", reply.Text, DateTime.UtcNow), ct);
        Activity.Current?.SetTag("oms.chat_model", model.Name);
        Activity.Current?.SetTag("oms.chat_tools", string.Join(",", reply.ToolsUsed));
        Activity.Current?.SetTag("oms.chat_blocked", reply.Blocked);
        return new ChatReplyDto(conversationId, reply.Text, reply.ToolsUsed, reply.Blocked, reply.SuggestHandoff || ChatPolicy.WantsHuman(masked), model.Name);
    }

    [HttpGet("conversations/{id:guid}"), Authorize(Policies.Customer)]
    public async Task<ActionResult<IEnumerable<ChatTurnDto>>> History(Guid id, CancellationToken ct)
    {
        if (await store.GetOwnerAsync(Tenant.Code, id, ct) != User.CustomerId()) return NotFound();
        return (await store.GetAsync(Tenant.Code, id, 50, ct)).Select(t => new ChatTurnDto(t.Role, t.Text, t.At)).ToList();
    }

    /// <summary>"Talk to a person": raises a request for an adviser, with the recent conversation attached.</summary>
    [HttpPost("handoff"), Authorize(Policies.Customer)]
    public async Task<ActionResult<HandoffDto>> Handoff(HandoffRequest req, CancellationToken ct)
    {
        var customerId = User.CustomerId();
        IReadOnlyList<TicketTurn> transcript = [];
        if (req.ConversationId is { } cid)
        {
            if (await store.GetOwnerAsync(Tenant.Code, cid, ct) != customerId) return NotFound();
            transcript = (await store.GetAsync(Tenant.Code, cid, 20, ct)).Select(t => new TicketTurn(t.Role, t.Text, t.At)).ToList();
        }
        var id = Guid.NewGuid();
        var ticket = new ChatTicket(Tenant.Code, id, $"TK-{id.ToString("N")[..6].ToUpperInvariant()}", customerId, User.FindFirstValue(OmsClaims.Name) ?? "",
            req.ConversationId, req.Note is { Length: > 0 } n ? PiiMasker.Mask(n.Trim()) : null, DateTime.UtcNow, "Open", transcript);
        await store.SaveTicketAsync(ticket, ct);
        return new HandoffDto(ticket.Reference, ticket.CreatedAt);
    }

    [HttpGet("admin/tickets"), Authorize(Policies.BackOffice)]
    public async Task<IEnumerable<TicketDto>> Tickets(CancellationToken ct) =>
        (await store.ListTicketsAsync(Tenant.Code, 100, ct)).Select(t => new TicketDto(t.Id, t.Reference, t.CustomerId, t.CustomerName, t.Note, t.CreatedAt, t.Status, t.Transcript));

    private static string FirstName(string? fullName) => string.IsNullOrWhiteSpace(fullName) ? "there" : fullName.Trim().Split(' ')[0];
}
