using Microsoft.Extensions.Caching.Memory;

namespace PaymentApi.Services;

public class IdempotencyStore(IMemoryCache cache)
{
    private static readonly TimeSpan Ttl = TimeSpan.FromHours(24);

    public bool TryGet(string merchantId, string key, out Guid paymentId)
    {
        if (cache.TryGetValue<Guid>(Build(merchantId, key), out var id))
        {
            paymentId = id;
            return true;
        }
        paymentId = default;
        return false;
    }

    public void Set(string merchantId, string key, Guid paymentId)
        => cache.Set(Build(merchantId, key), paymentId, Ttl);

    private static string Build(string merchantId, string key) => $"idem:{merchantId}:{key}";
}
