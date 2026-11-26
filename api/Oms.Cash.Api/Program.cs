using Oms.Cash.Api;
using Oms.Core.Cash;
using Oms.Core.Messaging;
using Oms.ServiceDefaults;

var builder = WebApplication.CreateBuilder(args);
builder.AddOmsServiceDefaults<CashDbContext>("cash");
builder.Services
    .AddEventHandler<KycStatusChanged, KycStatusChangedHandler>()
    .AddEventHandler<OrderPlaced, OrderPlacedHandler>()
    .AddEventHandler<OrderCancelled, OrderCancelledHandler>()
    .AddEventHandler<OrderExecuted, OrderExecutedHandler>();

var app = builder.Build();
app.UseOmsServiceDefaults<CashDbContext>("cash");
await app.RunOmsAsync<CashDbContext>();
