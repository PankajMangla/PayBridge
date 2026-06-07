using PayBridge.Shared;
using System.Diagnostics.Metrics;

namespace PaymentApi.Services;

/// <summary>
/// Custom business metrics for the payment API. Tags are deliberately low
/// cardinality (status, method, outcome) — never merchantId or email.
/// </summary>
public class PaymentMetrics
{
    private readonly Counter<long> _payments;
    private readonly Histogram<double> _duration;
    private readonly Counter<long> _circuitOpen;

    public PaymentMetrics()
    {
        _payments = Telemetry.Meter.CreateCounter<long>(
            "paybridge.payments.total", unit: "{payment}",
            description: "Payments processed, tagged by terminal-ish status and method.");

        _duration = Telemetry.Meter.CreateHistogram<double>(
            "paybridge.payment.duration", unit: "ms",
            description: "End-to-end latency of POST /api/payments handling.");

        _circuitOpen = Telemetry.Meter.CreateCounter<long>(
            "paybridge.provider.circuit_open.total", unit: "{event}",
            description: "Times the provider call was short-circuited by the open circuit breaker.");
    }

    public void RecordPayment(PaymentStatus status, PaymentMethod method) =>
        _payments.Add(1,
            new("status", status.ToString()),
            new("method", method.ToString()));

    public void RecordDuration(double ms, string outcome) =>
        _duration.Record(ms, new KeyValuePair<string, object?>("outcome", outcome));

    public void RecordCircuitOpen() => _circuitOpen.Add(1);
}
