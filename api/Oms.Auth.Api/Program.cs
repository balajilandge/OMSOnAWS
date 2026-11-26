using Oms.Auth.Api;
using Oms.Core.Auth;
using Oms.Core.Messaging;
using Oms.ServiceDefaults;

var builder = WebApplication.CreateBuilder(args);
builder.AddOmsServiceDefaults<AuthDbContext>("auth");
builder.Services.AddEventHandler<KycStatusChanged, KycStatusChangedHandler>();

var app = builder.Build();
app.UseOmsServiceDefaults<AuthDbContext>("auth");
await app.RunOmsAsync<AuthDbContext>();
