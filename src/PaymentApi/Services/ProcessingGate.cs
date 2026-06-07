using PayBridge.Shared;
using System.Diagnostics.Metrics;

namespace PaymentApi.Services;

/// <summary>
/// Runtime kill switch so an operator can disable payment acceptance without
/// restarting the service (e.g. during a provider outage). State is exposed as
/// a gauge so the dashboard reflects it. In-memory by design — for multi-replica
/// deployments this would move to Redis/config so all instances agree.
/// </summary>
public class ProcessingGate
{
    private volatile bool _enabled = true;

    public ProcessingGate()
    {
        Telemetry.Meter.CreateObservableGauge(
            "paybridge.processing.enabled",
            () => _enabled ? 1 : 0,
            description: "1 when payment processing is enabled, 0 when an operator has disabled it.");
    }

    public bool Enabled => _enabled;

    public void Enable() => _enabled = true;
    public void Disable() => _enabled = false;
}
