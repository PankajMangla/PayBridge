using FraudService.Services;
using PayBridge.Shared;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddGrpc();
builder.Services.AddPayBridgeTelemetry("fraud-service");

var app = builder.Build();

app.MapGrpcService<FraudServiceImpl>();
app.MapGet("/", () => "Fraud service running. gRPC only.");

app.Run();
