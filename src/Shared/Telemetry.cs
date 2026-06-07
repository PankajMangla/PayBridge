using Confluent.Kafka;
using Microsoft.Extensions.DependencyInjection;
using OpenTelemetry;
using OpenTelemetry.Context.Propagation;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Text;

namespace PayBridge.Shared;

public static class Telemetry
{
    public const string SourceName = "PayBridge";
    public const string MeterName = "PayBridge";
    public static readonly ActivitySource ActivitySource = new(SourceName);
    public static readonly Meter Meter = new(MeterName);

    public static IServiceCollection AddPayBridgeTelemetry(this IServiceCollection services, string serviceName)
    {
        services.AddOpenTelemetry()
            .ConfigureResource(r => r.AddService(serviceName))
            .WithTracing(t => t
                .AddSource(SourceName)
                .AddAspNetCoreInstrumentation()
                .AddHttpClientInstrumentation()
                .AddGrpcClientInstrumentation()
                .AddOtlpExporter())
            .WithMetrics(m => m
                .AddMeter(MeterName)
                .AddAspNetCoreInstrumentation()
                .AddHttpClientInstrumentation()
                .AddOtlpExporter())
            .WithLogging(l => l.AddOtlpExporter());

        return services;
    }
}

public static class KafkaTracePropagation
{
    private static readonly TextMapPropagator Propagator = Propagators.DefaultTextMapPropagator;

    public static void Inject<TKey, TValue>(this Message<TKey, TValue> message, ActivityContext context)
    {
        message.Headers ??= new Headers();
        Propagator.Inject(
            new PropagationContext(context, Baggage.Current),
            message.Headers,
            (headers, key, value) => headers.Add(key, Encoding.UTF8.GetBytes(value)));
    }

    public static PropagationContext Extract(Headers? headers)
    {
        if (headers is null) return default;
        return Propagator.Extract(default, headers, (h, key) =>
        {
            if (h.TryGetLastBytes(key, out var bytes))
                return new[] { Encoding.UTF8.GetString(bytes) };
            return Array.Empty<string>();
        });
    }
}
