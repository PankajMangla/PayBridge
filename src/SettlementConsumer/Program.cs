using Microsoft.EntityFrameworkCore;
using PayBridge.Shared;
using SettlementConsumer;

var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddDbContext<SettlementDbContext>(opt =>
    opt.UseNpgsql(builder.Configuration.GetConnectionString("Postgres")
        ?? "Host=postgres;Database=paybridge;Username=paybridge;Password=paybridge"));

builder.Services.AddPayBridgeTelemetry("settlement-consumer");
builder.Services.AddHostedService<KafkaConsumerWorker>();

var host = builder.Build();

using (var scope = host.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<SettlementDbContext>();
    var attempts = 0;
    while (attempts++ < 10)
    {
        try { db.Database.EnsureCreated(); break; }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"DB not ready ({attempts}/10): {ex.Message}");
            await Task.Delay(2000);
        }
    }
}

host.Run();
