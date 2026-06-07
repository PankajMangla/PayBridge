using Microsoft.EntityFrameworkCore;
using PayBridge.Shared;

namespace SettlementConsumer;

public class SettlementRecord
{
    public long Id { get; set; }
    public Guid PaymentId { get; set; }
    public string MerchantId { get; set; } = "";
    public decimal Amount { get; set; }
    public string Currency { get; set; } = "";
    public PaymentStatus FinalStatus { get; set; }
    public string? ProviderTransactionId { get; set; }
    public DateTime EventTimestamp { get; set; }
    public DateTime PersistedAt { get; set; }
}

public class SettlementDbContext(DbContextOptions<SettlementDbContext> options) : DbContext(options)
{
    public DbSet<SettlementRecord> Settlements => Set<SettlementRecord>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<SettlementRecord>(e =>
        {
            e.HasKey(s => s.Id);
            e.HasIndex(s => s.PaymentId);
            e.HasIndex(s => s.ProviderTransactionId);
            e.Property(s => s.Amount).HasPrecision(18, 4);
        });
    }
}
