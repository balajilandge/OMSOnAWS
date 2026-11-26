using Oms.Auth.Api;
using Oms.Core.Auth;
using Oms.Core.Messaging;
using Oms.ServiceDefaults;

var builder = WebApplication.CreateBuilder(args);
builder.AddOmsServiceDefaults<AuthDbContext>("auth");
builder.Services.AddEventHandler<KycStatusChanged, KycStatusChangedHandler>();

// Sign-in MFA: one-time codes delivered by SMS through the Notifications service.
builder.Services.Configure<MfaOptions>(builder.Configuration.GetSection("Mfa"));
builder.Services.AddScoped<OtpService>();

var app = builder.Build();
app.UseOmsServiceDefaults<AuthDbContext>("auth");
await app.RunOmsAsync<AuthDbContext>();
