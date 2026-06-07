namespace PayBridge.Shared;

public record CreatePaymentRequest(
    string MerchantId,
    string IdempotencyKey,
    decimal Amount,
    string Currency,
    string CustomerEmail,
    PaymentMethod Method);

public enum PaymentMethod { CreditCard, DebitCard, BankTransfer, Wallet }

public enum PaymentStatus { Created, FraudChecking, Submitted, Completed, Failed }

public record PaymentEvent(
    Guid PaymentId,
    string MerchantId,
    string EventType,
    decimal Amount,
    string Currency,
    string? ProviderTransactionId,
    string? FailureReason,
    DateTime Timestamp);

public record ProviderRequest(
    Guid PaymentId,
    decimal Amount,
    string Currency,
    string Method);

public record ProviderResponse(
    string ProviderTransactionId,
    string Status,
    string? FailureReason);

public record ProviderWebhook(
    string ProviderTransactionId,
    string Status,
    DateTime Timestamp,
    Dictionary<string, string> Metadata);
