using Confluent.Kafka;
using Microsoft.EntityFrameworkCore;
using OpenTelemetry;
using PayBridge.Shared;
using System.Diagnostics;
using System.Text.Json;

namespace SettlementConsumer;

public class KafkaConsumerWorker(
    IServiceScopeFactory scopeFactory,
    IConfiguration config,
    ILogger<KafkaConsumerWorker> logger) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken)
        => Task.Run(() => Loop(stoppingToken), stoppingToken);

    private async Task Loop(CancellationToken ct)
    {
        var bootstrap = config["Kafka:BootstrapServers"] ?? "kafka:9092";
        var topic = config["Kafka:Topic"] ?? "payments";

        var consumerConfig = new ConsumerConfig
        {
            BootstrapServers = bootstrap,
            GroupId = "settlement-consumer",
            AutoOffsetReset = AutoOffsetReset.Earliest,
            EnableAutoCommit = false
        };

        using var consumer = new ConsumerBuilder<string, string>(consumerConfig).Build();
        consumer.Subscribe(topic);
        logger.LogInformation("Subscribed to {Topic} on {Bootstrap}", topic, bootstrap);

        while (!ct.IsCancellationRequested)
        {
            try
            {
                var result = consumer.Consume(ct);
                if (result is null) continue;

                var parent = KafkaTracePropagation.Extract(result.Message.Headers);
                using var activity = Telemetry.ActivitySource.StartActivity(
                    $"kafka.consume {topic}", ActivityKind.Consumer, parent.ActivityContext);
                activity?.SetTag("messaging.system", "kafka");
                activity?.SetTag("messaging.destination.name", topic);

                await HandleAsync(result.Message.Value, ct);
                consumer.Commit(result);
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex)
            {
                logger.LogError(ex, "Consume loop error");
                await Task.Delay(1000, ct);
            }
        }
    }

    private async Task HandleAsync(string json, CancellationToken ct)
    {
        var evt = JsonSerializer.Deserialize<PaymentEvent>(json);
        if (evt is null) return;

        if (evt.EventType is not ("PaymentCompleted" or "PaymentFailed"))
        {
            logger.LogDebug("Ignoring {EventType} for {PaymentId}", evt.EventType, evt.PaymentId);
            return;
        }

        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SettlementDbContext>();

        var exists = await db.Settlements.AnyAsync(s => s.PaymentId == evt.PaymentId, ct);
        if (exists)
        {
            logger.LogInformation("Duplicate settlement for {PaymentId}, skipping", evt.PaymentId);
            return;
        }

        db.Settlements.Add(new SettlementRecord
        {
            PaymentId = evt.PaymentId,
            MerchantId = evt.MerchantId,
            Amount = evt.Amount,
            Currency = evt.Currency,
            FinalStatus = evt.EventType == "PaymentCompleted" ? PaymentStatus.Completed : PaymentStatus.Failed,
            ProviderTransactionId = evt.ProviderTransactionId,
            EventTimestamp = evt.Timestamp,
            PersistedAt = DateTime.UtcNow
        });
        await db.SaveChangesAsync(ct);

        logger.LogInformation("Settled {PaymentId} as {Status}", evt.PaymentId, evt.EventType);
    }
}
