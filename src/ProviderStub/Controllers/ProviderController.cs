using Microsoft.AspNetCore.Mvc;
using PayBridge.Shared;
using System.Text.Json;

namespace ProviderStub.Controllers;

[ApiController]
[Route("provider")]
public class ProviderController(ILogger<ProviderController> logger, IHttpClientFactory httpFactory, IConfiguration config) : ControllerBase
{
    [HttpPost("charge")]
    public async Task<IActionResult> Charge([FromBody] ProviderRequest request)
    {
        await Task.Delay(Random.Shared.Next(50, 250));

        var success = Random.Shared.NextDouble() < 0.9;
        var txId = $"prov_{Guid.NewGuid():N}";

        logger.LogInformation("Provider charge {PaymentId} amount={Amount} {Currency} success={Success} txId={TxId}",
            request.PaymentId, request.Amount, request.Currency, success, txId);

        _ = Task.Run(() => SendWebhookAsync(txId, request.PaymentId, success));

        return Ok(new ProviderResponse(
            txId,
            success ? "PENDING" : "FAILED",
            success ? null : "card_declined"));
    }

    private async Task SendWebhookAsync(string txId, Guid paymentId, bool success)
    {
        try
        {
            await Task.Delay(Random.Shared.Next(200, 800));

            var webhookUrl = config["WebhookUrl"] ?? "http://payment-api:8080/webhooks/provider";
            var client = httpFactory.CreateClient();

            var payload = new ProviderWebhook(
                txId,
                success ? "SUCCESS" : "FAILED",
                DateTime.UtcNow,
                new Dictionary<string, string> { ["paybridge_payment_id"] = paymentId.ToString() });

            var content = new StringContent(JsonSerializer.Serialize(payload), System.Text.Encoding.UTF8, "application/json");
            await client.PostAsync(webhookUrl, content);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to send webhook for {TxId}", txId);
        }
    }
}
