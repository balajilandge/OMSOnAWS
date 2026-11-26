using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Oms.Core.Tenancy;
using Oms.ServiceDefaults;

namespace Oms.Notify.Api.Controllers;

public record SmsLogDto(Guid Id, DateTime CreatedAt, string Purpose, string To, string Body, string Status, string Gateway,
    string? ProviderMessageId, string? Error, string? Reference, string? TestCode);

[ApiController]
[Route("api/notify")]
public class NotifyController(INotifyStore store, ITenantContext tenant) : ControllerBase
{
    /// <summary>The tenant's recent SMS (masked). In simulated test mode the OTP code is included for testers.</summary>
    [HttpGet("messages"), Authorize(Policies.BackOffice)]
    public async Task<IEnumerable<SmsLogDto>> Messages([FromQuery] int take = 100) =>
        (await store.RecentSmsAsync(tenant.Tenant!, Math.Clamp(take, 1, 500), HttpContext.RequestAborted))
            .Select(s => new SmsLogDto(s.Id, s.CreatedAt, s.Purpose, s.To, s.Body, s.Status, s.Gateway, s.ProviderMessageId, s.Error, s.Reference, s.TestCode));
}
