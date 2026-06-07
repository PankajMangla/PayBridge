using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PayBridge.Shared;
using PaymentApi.Data;
using PaymentApi.Services;

namespace PaymentApi.Controllers;

[ApiController]
[Route("webhooks/provider")]
public class WebhooksController(
    PaymentDbContext db,
    KafkaPublisher publisher,
    ILogger<WebhooksController> logger) : ControllerBase
{
    [HttpPost]
    public async Task<IActionResult> Receive([FromBody] ProviderWebhook payload)
    {
        if (!payload.Metadata.TryGetValue("paybridge_payment_id", out var paymentIdStr)
            || !Guid.TryParse(paymentIdStr, out var paymentId))
        {
            return BadRequest(new { error = "missing paybridge_payment_id" });
        }

        var payment = await db.Payments.FirstOrDefaultAsync(p => p.Id == paymentId);
        if (payment is null) return NotFound();

        if (payment.Status is PaymentStatus.Completed or PaymentStatus.Failed)
        {
            logger.LogInformation("Webhook for already-terminal payment {PaymentId}, ignoring", paymentId);
            return Ok();
        }

        var eventType = payload.Status == "SUCCESS" ? "PaymentCompleted" : "PaymentFailed";
        payment.Status = payload.Status == "SUCCESS" ? PaymentStatus.Completed : PaymentStatus.Failed;
        payment.CompletedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();

        await publisher.PublishAsync(new PaymentEvent(
            payment.Id, payment.MerchantId, eventType,
            payment.Amount, payment.Currency, payment.ProviderTransactionId,
            payment.FailureReason, DateTime.UtcNow));

        return Ok();
    }
}
