using Oms.Core.Messaging;
using Oms.Core.Orders;
using Oms.Orders.Api;
using Oms.ServiceDefaults;

var builder = WebApplication.CreateBuilder(args);
builder.AddOmsServiceDefaults<OrdersDbContext>("orders");

// Order saga orchestrator (talks to the Cash service through commands and replies) + its timeout check.
builder.Services.AddScoped<OrderSagaOrchestrator>();
builder.Services.AddSingleton<IPeriodicTask, OrderSagaTimeoutTask>();
builder.Services.AddSingleton<IPeriodicTask, OrderSagaRetentionTask>();

builder.Services
    .AddEventHandler<KycStatusChanged, KycStatusChangedHandler>()
    .AddEventHandler<CashReserved, CashReservedHandler>()
    .AddEventHandler<CashReservationFailed, CashReservationFailedHandler>()
    .AddEventHandler<CashCaptured, CashCapturedHandler>()
    .AddEventHandler<CashCaptureFailed, CashCaptureFailedHandler>()
    .AddEventHandler<CashReleased, CashReleasedHandler>()
    .AddEventHandler<CashCredited, CashCreditedHandler>()
    .AddEventHandler<CashCreditFailed, CashCreditFailedHandler>();

var app = builder.Build();
app.UseOmsServiceDefaults<OrdersDbContext>("orders");
await app.RunOmsAsync<OrdersDbContext>();
