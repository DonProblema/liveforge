using Liveforge.Domain.Economy;
using Liveforge.Domain.Players;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Liveforge.Infrastructure.Persistence.Configurations;

internal sealed class WalletConfiguration : IEntityTypeConfiguration<Wallet>
{
    public void Configure(EntityTypeBuilder<Wallet> builder)
    {
        builder.ToTable("wallets", table =>
            // Last line of defence: whatever a bug in the application does, a balance can never go negative.
            table.HasCheckConstraint("ck_wallets_balance_non_negative", "balance >= 0"));
        builder.HasKey(w => new { w.PlayerId, w.Currency });
        builder.Property(w => w.Currency).HasConversion<string>().HasMaxLength(16);

        builder.HasOne<Player>().WithMany().HasForeignKey(w => w.PlayerId).OnDelete(DeleteBehavior.Cascade);

        // Optimistic concurrency on xmin: of two purchases racing on the same balance, the second UPDATE matches
        // no row and fails, and the purchase is retried from a fresh read.
        builder.Property<uint>("xmin").HasColumnType("xid").ValueGeneratedOnAddOrUpdate().IsConcurrencyToken();
    }
}

internal sealed class LedgerEntryConfiguration : IEntityTypeConfiguration<LedgerEntry>
{
    public void Configure(EntityTypeBuilder<LedgerEntry> builder)
    {
        builder.ToTable("ledger_entries");
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).ValueGeneratedNever();
        builder.Property(e => e.Currency).HasConversion<string>().HasMaxLength(16);
        builder.Property(e => e.Reason).HasConversion<string>().HasMaxLength(32);

        // Identity column: the ledger's order. A player's history is read newest first and paged by it.
        builder.Property(e => e.Sequence).UseIdentityAlwaysColumn();
        builder.HasIndex(e => e.Sequence).IsUnique();
        builder.HasIndex(e => new { e.PlayerId, e.Sequence }).IsDescending(false, true);
        builder.HasIndex(e => e.ReferenceId);

        builder.HasOne<Player>().WithMany().HasForeignKey(e => e.PlayerId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class StoreOfferConfiguration : IEntityTypeConfiguration<StoreOffer>
{
    public void Configure(EntityTypeBuilder<StoreOffer> builder)
    {
        builder.ToTable("store_offers", table =>
        {
            table.HasCheckConstraint("ck_store_offers_price_positive", "price_amount > 0");
            table.HasCheckConstraint("ck_store_offers_quantity_positive", "quantity > 0");
        });
        builder.HasKey(o => o.Sku);
        builder.Property(o => o.Sku).HasMaxLength(StoreOffer.MaxKeyLength);
        builder.Property(o => o.Name).HasMaxLength(128).IsRequired();
        builder.Property(o => o.ItemKey).HasMaxLength(StoreOffer.MaxKeyLength).IsRequired();
        builder.Ignore(o => o.Price);
        builder.Property<Currency>("PriceCurrency").HasConversion<string>().HasMaxLength(16);
        builder.Property<long>("PriceAmount");

        // Starter catalog, so a fresh environment has something to buy. The admin panel (phase 2) will manage it.
        builder.HasData(
            Offer("skin-neon-runner", "Neon Runner skin", "skin-neon-runner", 1, 800, maxOwned: 1),
            Offer("revive-pack-3", "3 revive tokens", "revive-token", 3, 150, maxOwned: null),
            Offer("xp-booster-1h", "XP booster (1 hour)", "xp-booster-1h", 1, 300, maxOwned: null));
    }

    private static object Offer(string sku, string name, string itemKey, int quantity, long coins, int? maxOwned) => new
    {
        Sku = sku,
        Name = name,
        ItemKey = itemKey,
        Quantity = quantity,
        PriceCurrency = Currency.Coins,
        PriceAmount = coins,
        MaxOwned = maxOwned,
        IsActive = true,
    };
}

internal sealed class InventoryItemConfiguration : IEntityTypeConfiguration<InventoryItem>
{
    public void Configure(EntityTypeBuilder<InventoryItem> builder)
    {
        builder.ToTable("inventory_items", table =>
            table.HasCheckConstraint("ck_inventory_items_quantity_non_negative", "quantity >= 0"));
        builder.HasKey(i => new { i.PlayerId, i.ItemKey });
        builder.Property(i => i.ItemKey).HasMaxLength(StoreOffer.MaxKeyLength);

        builder.HasOne<Player>().WithMany().HasForeignKey(i => i.PlayerId).OnDelete(DeleteBehavior.Cascade);
        builder.Property<uint>("xmin").HasColumnType("xid").ValueGeneratedOnAddOrUpdate().IsConcurrencyToken();
    }
}

internal sealed class PurchaseConfiguration : IEntityTypeConfiguration<Purchase>
{
    public void Configure(EntityTypeBuilder<Purchase> builder)
    {
        builder.ToTable("purchases");
        builder.HasKey(p => p.Id);
        builder.Property(p => p.Id).ValueGeneratedNever();
        builder.Property(p => p.IdempotencyKey)
            .HasConversion(key => key.Value, value => IdempotencyKey.FromTrusted(value))
            .HasMaxLength(IdempotencyKey.MaxLength);
        builder.Property(p => p.Sku).HasMaxLength(StoreOffer.MaxKeyLength).IsRequired();
        builder.Property(p => p.ItemKey).HasMaxLength(StoreOffer.MaxKeyLength).IsRequired();
        builder.Ignore(p => p.Price);
        builder.Property<Currency>("PriceCurrency").HasConversion<string>().HasMaxLength(16);
        builder.Property<long>("PriceAmount");

        // The idempotency guarantee itself: one purchase per (player, key), even for requests racing each other.
        builder.HasIndex(p => new { p.PlayerId, p.IdempotencyKey }).IsUnique();

        builder.HasOne<Player>().WithMany().HasForeignKey(p => p.PlayerId).OnDelete(DeleteBehavior.Cascade);
    }
}
