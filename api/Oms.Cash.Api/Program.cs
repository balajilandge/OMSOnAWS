using Oms.Cash.Api;
using Oms.Core.Cash;
using Oms.Core.Messaging;
using Oms.ServiceDefaults;

var builder = WebApplication.CreateBuilder(args);
builder.AddOmsServiceDefaults<CashDbContext>("cash");
builder.Services
    .AddEventHandler<KycStatusChanged, KycStatusChangedHandler>()
    // Order saga participant (orchestrated by the Orders service)
    .AddEventHandler<ReserveCash, ReserveCashHandler>()
    .AddEventHandler<CaptureCash, CaptureCashHandler>()
    .AddEventHandler<ReleaseCash, ReleaseCashHandler>()
    .AddEventHandler<CreditCash, CreditCashHandler>();

var app = builder.Build();
app.UseOmsServiceDefaults<CashDbContext>("cash");
await app.RunOmsAsync<CashDbContext>();
