using Amazon.BedrockRuntime;
using Amazon.DynamoDBv2;
using Oms.Chat.Api;
using Oms.Core.Messaging;
using Oms.ServiceDefaults;

// Customer chatbot microservice. Runs outside the VPC (it calls Bedrock and the API over the internet) and keeps
// conversations in DynamoDB. Locally it uses a simulated model so nothing needs AWS.
var builder = WebApplication.CreateBuilder(args);
builder.AddOmsServiceDefaults("chat");

var config = builder.Configuration;
builder.Services.Configure<ChatOptions>(config.GetSection("Chat"));
builder.Services.AddHttpContextAccessor();
builder.Services.AddHttpClient<IChatTools, HttpChatTools>().ConfigureHttpClient(c => c.Timeout = TimeSpan.FromSeconds(10));

if (string.Equals(config["Chat:Store"], "Memory", StringComparison.OrdinalIgnoreCase))
    builder.Services.AddSingleton<IChatStore, InMemoryChatStore>();
else
{
    builder.Services.AddSingleton<IAmazonDynamoDB>(_ => new AmazonDynamoDBClient());
    builder.Services.AddSingleton<IChatStore, DynamoChatStore>();
}

if (string.Equals(config["Chat:Provider"], "Bedrock", StringComparison.OrdinalIgnoreCase))
{
    builder.Services.AddSingleton<IAmazonBedrockRuntime>(_ => new AmazonBedrockRuntimeClient());
    builder.Services.AddSingleton<IChatModel, BedrockChatModel>();
}
else
    builder.Services.AddSingleton<IChatModel, SimulatedChatModel>();

builder.Services.AddSingleton<IEventProcessor, NoEvents>();   // the chatbot consumes no events

var app = builder.Build();
app.UseOmsServiceDefaults("chat");
await app.RunOmsAsync();

/// <summary>Satisfies the shared host's local events endpoint; Chat has no event subscriptions.</summary>
sealed class NoEvents : IEventProcessor
{
    public Task ProcessAsync(EventEnvelope env, CancellationToken ct) => Task.CompletedTask;
}
