using Oms.Core.Kyc;
using Oms.Core.Messaging;
using Oms.Kyc.Api;
using Oms.ServiceDefaults;

var builder = WebApplication.CreateBuilder(args);
builder.AddOmsServiceDefaults<KycDbContext>("kyc");
builder.Services.AddEventHandler<CustomerRegistered, CustomerRegisteredHandler>();

var app = builder.Build();
app.UseOmsServiceDefaults<KycDbContext>("kyc");
await app.RunOmsAsync<KycDbContext>();
