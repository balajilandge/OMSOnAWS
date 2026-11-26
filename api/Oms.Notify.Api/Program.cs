using Amazon.DynamoDBv2;
using Oms.Core.Messaging;
using Oms.Notify.Api;
using Oms.ServiceDefaults;

// Notifications microservice: delivers SMS (sign-in / verification OTPs, order outcomes) through an external gateway.
// Runs outside the VPC (internet access for the provider) and keeps its data in DynamoDB.
var builder = WebApplication.CreateBuilder(args);
builder.AddOmsServiceDefaults("notify");

var config = builder.Configuration;
builder.Services.Configure<SmsOptions>(config.GetSection("Sms"));
if (string.Equals(config["Notify:Store"], "Memory", StringComparison.OrdinalIgnoreCase))
    builder.Services.AddSingleton<INotifyStore, InMemoryNotifyStore>();
else
{
    builder.Services.AddSingleton<IAmazonDynamoDB>(_ => new AmazonDynamoDBClient());
    builder.Services.AddSingleton<INotifyStore, DynamoNotifyStore>();
}
if (string.Equals(config["Sms:Provider"], "Http", StringComparison.OrdinalIgnoreCase))
    builder.Services.AddHttpClient<ISmsGateway, HttpSmsGateway>();
else
    builder.Services.AddSingleton<ISmsGateway, SimulatedSmsGateway>();

builder.Services.AddScoped<SmsSender>();
builder.Services.AddSingleton<IEventProcessor, NotifyEventProcessor>();
builder.Services
    .AddEventHandler<CustomerRegistered, CustomerRegisteredHandler>()
    .AddEventHandler<CustomerPhoneVerified, CustomerPhoneVerifiedHandler>()
    .AddEventHandler<SendOtpSms, SendOtpSmsHandler>()
    .AddEventHandler<OrderOutcome, OrderOutcomeHandler>();

var app = builder.Build();
app.UseOmsServiceDefaults("notify");
await app.RunOmsAsync();
