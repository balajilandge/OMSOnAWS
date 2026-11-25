using Oms.ServiceDefaults;

var builder = WebApplication.CreateBuilder(args);
builder.AddOmsServiceDefaults();

var app = builder.Build();
app.UseOmsServiceDefaults("auth");
app.Run();
