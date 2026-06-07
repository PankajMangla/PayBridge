using Confluent.Kafka;
using PayBridge.Shared;
using System.Diagnostics;
using System.Text.Json;

namespace PaymentApi.Services;

public class KafkaPublisher : IAsyncDisposable
{
    private readonly IProducer<string, string> producer;
    private readonly string topic;
    private readonly ILogger<KafkaPublisher> logger;

    public KafkaPublisher(IConfiguration config, ILogger<KafkaPublisher> logger)
    {
        var bootstrap = config["Kafka:BootstrapServers"] ?? "localhost:9092";
        topic = config["Kafka:Topic"] ?? "payments";
        this.logger = logger;

        var producerConfig = new ProducerConfig
        {
            BootstrapServers = bootstrap,
            EnableIdempotence = true,
            Acks = Acks.All
        };

        producer = new ProducerBuilder<string, string>(producerConfig).Build();
    }

    public async Task PublishAsync(PaymentEvent evt)
    {
        using var activity = Telemetry.ActivitySource.StartActivity($"kafka.publish {topic}", ActivityKind.Producer);
        activity?.SetTag("messaging.system", "kafka");
        activity?.SetTag("messaging.destination.name", topic);
        activity?.SetTag("payment.id", evt.PaymentId);
        activity?.SetTag("payment.event_type", evt.EventType);

        var message = new Message<string, string>
        {
            Key = evt.PaymentId.ToString(),
            Value = JsonSerializer.Serialize(evt)
        };

        message.Inject(activity?.Context ?? Activity.Current?.Context ?? default);

        try
        {
            await producer.ProduceAsync(topic, message);
            logger.LogInformation("Published {EventType} for {PaymentId}", evt.EventType, evt.PaymentId);
        }
        catch (Exception ex)
        {
            activity?.SetStatus(ActivityStatusCode.Error, ex.Message);
            throw;
        }
    }

    public ValueTask DisposeAsync()
    {
        producer.Flush(TimeSpan.FromSeconds(5));
        producer.Dispose();
        return ValueTask.CompletedTask;
    }
}
