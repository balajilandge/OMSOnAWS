using Oms.Core.Auth;
using Oms.Core.Messaging;

namespace Oms.Auth.Api;

/// <summary>Keeps the customer's KYC status (returned by /me and shown in the portals) in step with the KYC service.</summary>
public class KycStatusChangedHandler(AuthDbContext db) : IEventHandler<KycStatusChanged>
{
    public async Task HandleAsync(KycStatusChanged e, CancellationToken ct)
    {
        var customer = await db.Customers.FindAsync([e.CustomerId], ct);
        if (customer is not null) customer.KycStatus = e.Status;
    }
}
