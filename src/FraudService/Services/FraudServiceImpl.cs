using Grpc.Core;
using PayBridge.Fraud;

namespace FraudService.Services;

public class FraudServiceImpl(ILogger<FraudServiceImpl> logger) : FraudDetection.FraudDetectionBase
{
    public override async Task<FraudCheckResponse> CheckTransaction(FraudCheckRequest request, ServerCallContext context)
    {
        await Task.Delay(Random.Shared.Next(20, 120));

        var risk = Random.Shared.NextDouble();
        var approved = risk < 0.95;

        logger.LogInformation("Fraud check {PaymentId} amount={Amount} risk={Risk:F2} approved={Approved}",
            request.PaymentId, request.Amount, risk, approved);

        return new FraudCheckResponse
        {
            Approved = approved,
            RiskScore = risk,
            Reason = approved ? "ok" : "high_risk_score"
        };
    }
}
