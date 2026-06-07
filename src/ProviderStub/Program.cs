using PayBridge.Shared;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();
builder.Services.AddPayBridgeTelemetry("provider-stub");
builder.Services.AddHttpClient();

var app = builder.Build();
app.MapControllers();
app.MapGet("/", () => "Provider stub running.");

app.Run();
