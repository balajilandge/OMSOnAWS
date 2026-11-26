using Oms.Core.Kyc;
using Oms.Core.Messaging;

namespace Oms.Kyc.Api;

/// <summary>Creates (or completes) the KYC customer record when someone signs up in the Auth service.</summary>
public class CustomerRegisteredHandler(KycDbContext db) : IEventHandler<CustomerRegistered>
{
    public async Task HandleAsync(CustomerRegistered e, CancellationToken ct)
    {
        var customer = await db.Customers.FindAsync([e.CustomerId], ct);
        if (customer is null)
        {
            db.Customers.Add(new Customer { Id = e.CustomerId, FullName = e.FullName, Email = e.Email, Phone = e.Phone });
            return;
        }
        customer.FullName = e.FullName;
        customer.Email = e.Email;
        customer.Phone = e.Phone;
    }
}
