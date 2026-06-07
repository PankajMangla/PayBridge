using Microsoft.EntityFrameworkCore;
using PayBridge.Shared;
using PaymentApi.Data;
using PaymentApi.Services;

AppContext.SetSwitch("System.Net.Http.SocketsHttpHandler.Http2UnencryptedSupport", true);

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();
builder.Services.AddMemoryCache();

// Outbound provider client wrapped in a standard resilience pipeline:
// timeout + retry + circuit breaker. When the breaker is open the call throws
// fast instead of piling requests onto a dead provider.
builder.Services.AddHttpClient("provider", c =>
        c.BaseAddress = new Uri(builder.Configuration["Provider:Url"] ?? "http://provider-stub:8080"))
    .AddStandardResilienceHandler();

builder.Services.AddDbContext<PaymentDbContext>(opt =>
    opt.UseNpgsql(builder.Configuration.GetConnectionString("Postgres")
        ?? "Host=postgres;Database=paybridge;Username=paybridge;Password=paybridge"));

builder.Services.AddSingleton<IdempotencyStore>();
builder.Services.AddSingleton<KafkaPublisher>();
builder.Services.AddSingleton<PaymentMetrics>();
builder.Services.AddSingleton<ProcessingGate>();

builder.Services.AddPayBridgeTelemetry("payment-api");

builder.Services.AddHealthChecks();

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<PaymentDbContext>();
    var attempts = 0;
    while (attempts++ < 10)
    {
        try { db.Database.EnsureCreated(); break; }
        catch (Exception ex)
        {
            app.Logger.LogWarning("DB not ready ({Attempt}/10): {Msg}", attempts, ex.Message);
            await Task.Delay(2000);
        }
    }
}

app.MapControllers();

// Liveness: process is up. Never touches dependencies — a failing dependency
// must not get the container killed by the orchestrator.
app.MapGet("/health/live", () => Results.Ok(new { status = "alive" }));

// Readiness: only the *critical* dependency (Postgres) can fail readiness.
// Kafka/cache degradation is reported but does not pull the pod from rotation,
// because the API can still accept and persist payments without them.
app.MapGet("/health/ready", async (PaymentDbContext db, ProcessingGate gate) =>
{
    try
    {
        await db.Database.ExecuteSqlRawAsync("SELECT 1");
        return Results.Ok(new { status = "ready", processingEnabled = gate.Enabled });
    }
    catch (Exception ex)
    {
        return Results.Json(new { status = "unhealthy", reason = ex.Message }, statusCode: 503);
    }
});

// Operator kill switch — disable/enable payment acceptance without a restart.
app.MapPost("/admin/processing/disable", (ProcessingGate gate, ILogger<Program> log) =>
{
    gate.Disable();
    log.LogWarning("Payment processing DISABLED by operator");
    return Results.Ok(new { processingEnabled = false });
});
app.MapPost("/admin/processing/enable", (ProcessingGate gate, ILogger<Program> log) =>
{
    gate.Enable();
    log.LogWarning("Payment processing ENABLED by operator");
    return Results.Ok(new { processingEnabled = true });
});

app.Run();

public partial class Program { }
