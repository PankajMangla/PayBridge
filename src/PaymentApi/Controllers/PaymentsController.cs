using Grpc.Net.Client;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PayBridge.Fraud;
using PayBridge.Shared;
using PaymentApi.Data;
using PaymentApi.Services;
using Polly.CircuitBreaker;
using System.Diagnostics;

namespace PaymentApi.Controllers;

[ApiController]
[Route("api/payments")]
public class PaymentsController(
    PaymentDbContext db,
    IdempotencyStore idempotency,
    KafkaPublisher publisher,
    IHttpClientFactory httpFactory,
    PaymentMetrics metrics,
    ProcessingGate gate,
    IConfiguration config,
    ILogger<PaymentsController> logger) : ControllerBase
{
    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CreatePaymentRequest request)
    {
        if (!gate.Enabled)
        {
            logger.LogWarning("Rejecting payment — processing disabled by operator");
            return StatusCode(503, new { error = "payment processing temporarily disabled" });
        }

        var sw = Stopwatch.StartNew();

        if (idempotency.TryGet(request.MerchantId, request.IdempotencyKey, out var existingId))
        {
            logger.LogInformation("Idempotent replay {Key} -> {PaymentId}", request.IdempotencyKey, existingId);
            var existing = await db.Payments.FindAsync(existingId);
            return Ok(new { paymentId = existingId, status = existing?.Status.ToString() });
        }

        var payment = new Payment
        {
            Id = Guid.NewGuid(),
            MerchantId = request.MerchantId,
            IdempotencyKey = request.IdempotencyKey,
            Amount = request.Amount,
            Currency = request.Currency,
            Method = request.Method,
            Status = PaymentStatus.Created,
            CreatedAt = DateTime.UtcNow
        };
        db.Payments.Add(payment);
        await db.SaveChangesAsync();
        idempotency.Set(request.MerchantId, request.IdempotencyKey, payment.Id);

        Activity.Current?.SetTag("payment.id", payment.Id);
        Activity.Current?.SetTag("merchant.id", payment.MerchantId);

        var fraud = await CheckFraudAsync(payment, request.CustomerEmail);
        if (!fraud.Approved)
        {
            payment.Status = PaymentStatus.Failed;
            payment.FailureReason = fraud.Reason;
            await db.SaveChangesAsync();
            metrics.RecordPayment(payment.Status, payment.Method);
            metrics.RecordDuration(sw.Elapsed.TotalMilliseconds, "fraud_rejected");
            return UnprocessableEntity(new { paymentId = payment.Id, status = payment.Status.ToString(), reason = fraud.Reason });
        }

        payment.Status = PaymentStatus.Submitted;
        await db.SaveChangesAsync();

        try
        {
            var providerResult = await CallProviderAsync(payment);
            payment.ProviderTransactionId = providerResult.ProviderTransactionId;
            if (providerResult.Status == "FAILED")
            {
                payment.Status = PaymentStatus.Failed;
                payment.FailureReason = providerResult.FailureReason;
            }
        }
        catch (BrokenCircuitException)
        {
            // Provider is down and the breaker is open: fail fast, mark the payment,
            // and surface it on a metric so on-call sees the circuit state.
            metrics.RecordCircuitOpen();
            payment.Status = PaymentStatus.Failed;
            payment.FailureReason = "provider_unavailable";
            await db.SaveChangesAsync();
            metrics.RecordPayment(payment.Status, payment.Method);
            metrics.RecordDuration(sw.Elapsed.TotalMilliseconds, "circuit_open");
            logger.LogError("Provider circuit open for payment {PaymentId}", payment.Id);
            return StatusCode(503, new { paymentId = payment.Id, status = payment.Status.ToString(), reason = "provider_unavailable" });
        }
        await db.SaveChangesAsync();

        await publisher.PublishAsync(new PaymentEvent(
            payment.Id, payment.MerchantId, "PaymentInitiated",
            payment.Amount, payment.Currency, payment.ProviderTransactionId,
            payment.FailureReason, DateTime.UtcNow));

        metrics.RecordPayment(payment.Status, payment.Method);
        metrics.RecordDuration(sw.Elapsed.TotalMilliseconds, "submitted");
        return Accepted(new { paymentId = payment.Id, status = payment.Status.ToString(), providerTransactionId = payment.ProviderTransactionId });
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get(Guid id)
    {
        var payment = await db.Payments.FindAsync(id);
        return payment is null ? NotFound() : Ok(payment);
    }

    private async Task<FraudCheckResponse> CheckFraudAsync(Payment payment, string customerEmail)
    {
        var channel = GrpcChannel.ForAddress(config["FraudService:Url"] ?? "http://fraud-service:8080");
        var client = new FraudDetection.FraudDetectionClient(channel);
        return await client.CheckTransactionAsync(new FraudCheckRequest
        {
            PaymentId = payment.Id.ToString(),
            MerchantId = payment.MerchantId,
            Amount = (double)payment.Amount,
            Currency = payment.Currency,
            CustomerEmail = customerEmail,
            PaymentMethod = payment.Method.ToString()
        });
    }

    private async Task<ProviderResponse> CallProviderAsync(Payment payment)
    {
        // Named "provider" client carries the resilience pipeline (retry + circuit breaker).
        var client = httpFactory.CreateClient("provider");
        var body = new ProviderRequest(payment.Id, payment.Amount, payment.Currency, payment.Method.ToString());
        var resp = await client.PostAsJsonAsync("/provider/charge", body);
        resp.EnsureSuccessStatusCode();
        return (await resp.Content.ReadFromJsonAsync<ProviderResponse>())!;
    }
}
