using Oms.Core.Messaging;
using Oms.Core.Orders;
using Oms.Orders.Api;
using Oms.ServiceDefaults;

var builder = WebApplication.CreateBuilder(args);
builder.AddOmsServiceDefaults<OrdersDbContext>("orders");
builder.Services
    .AddEventHandler<KycStatusChanged, KycStatusChangedHandler>()
    .AddEventHandler<CashReserved, CashReservedHandler>()
    .AddEventHandler<CashReservationFailed, CashReservationFailedHandler>();

var app = builder.Build();
app.UseOmsServiceDefaults<OrdersDbContext>("orders");
await app.RunOmsAsync<OrdersDbContext>();
