using Confluent.Kafka;
using Microsoft.Extensions.Caching.Memory;
using OpenTelemetry;
using OpenTelemetry.Context.Propagation;
using PayBridge.Shared;
using PaymentApi.Services;
using System.Diagnostics;
using Xunit;

namespace PayBridge.Tests;

public class IdempotencyStoreTests
{
    private static IdempotencyStore NewStore() =>
        new(new MemoryCache(new MemoryCacheOptions()));

    [Fact]
    public void Miss_returns_false()
    {
        var store = NewStore();
        Assert.False(store.TryGet("m1", "k1", out _));
    }

    [Fact]
    public void Set_then_get_returns_same_id()
    {
        var store = NewStore();
        var id = Guid.NewGuid();
        store.Set("m1", "k1", id);

        Assert.True(store.TryGet("m1", "k1", out var got));
        Assert.Equal(id, got);
    }

    [Fact]
    public void Keys_are_scoped_per_merchant()
    {
        var store = NewStore();
        store.Set("m1", "k1", Guid.NewGuid());
        Assert.False(store.TryGet("m2", "k1", out _));
    }
}

public class ProcessingGateTests
{
    [Fact]
    public void Defaults_to_enabled() => Assert.True(new ProcessingGate().Enabled);

    [Fact]
    public void Disable_then_enable_toggles()
    {
        var gate = new ProcessingGate();
        gate.Disable();
        Assert.False(gate.Enabled);
        gate.Enable();
        Assert.True(gate.Enabled);
    }
}

public class KafkaTracePropagationTests
{
    [Fact]
    public void Inject_then_extract_preserves_trace_context()
    {
        // In the real services the SDK installs the W3C propagator as the
        // global default; do the same here so we exercise the production path.
        Sdk.SetDefaultTextMapPropagator(new TraceContextPropagator());

        var ctx = new ActivityContext(
            ActivityTraceId.CreateRandom(),
            ActivitySpanId.CreateRandom(),
            ActivityTraceFlags.Recorded);

        var message = new Message<string, string> { Value = "x" };
        message.Inject(ctx);

        var extracted = KafkaTracePropagation.Extract(message.Headers);

        Assert.Equal(ctx.TraceId, extracted.ActivityContext.TraceId);
        Assert.Equal(ctx.SpanId, extracted.ActivityContext.SpanId);
    }
}
