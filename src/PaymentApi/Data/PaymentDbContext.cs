using Microsoft.EntityFrameworkCore;
using PayBridge.Shared;

namespace PaymentApi.Data;

public class Payment
{
    public Guid Id { get; set; }
    public string MerchantId { get; set; } = "";
    public string IdempotencyKey { get; set; } = "";
    public decimal Amount { get; set; }
    public string Currency { get; set; } = "";
    public PaymentMethod Method { get; set; }
    public PaymentStatus Status { get; set; }
    public string? ProviderTransactionId { get; set; }
    public string? FailureReason { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? CompletedAt { get; set; }
}

public class PaymentDbContext(DbContextOptions<PaymentDbContext> options) : DbContext(options)
{
    public DbSet<Payment> Payments => Set<Payment>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Payment>(e =>
        {
            e.HasKey(p => p.Id);
            e.HasIndex(p => new { p.MerchantId, p.IdempotencyKey }).IsUnique();
            e.HasIndex(p => p.ProviderTransactionId);
            e.Property(p => p.Amount).HasPrecision(18, 4);
        });
    }
}
