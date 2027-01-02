using Microsoft.EntityFrameworkCore;

namespace DigiByte.Pay.Api.Data;

public class DigiPayDbContext : DbContext
{
    public DigiPayDbContext(DbContextOptions<DigiPayDbContext> options) : base(options) { }

    public DbSet<PayMerchant> Merchants => Set<PayMerchant>();
    public DbSet<PayStore> Stores => Set<PayStore>();
    public DbSet<PaySession> Sessions => Set<PaySession>();
    public DbSet<MerchantSession> MerchantSessions => Set<MerchantSession>();
    public DbSet<PayApiKey> ApiKeys => Set<PayApiKey>();
    public DbSet<WebhookDelivery> WebhookDeliveries => Set<WebhookDelivery>();
    public DbSet<AuditEvent> AuditEvents => Set<AuditEvent>();
    public DbSet<IdempotencyRecord> IdempotencyRecords => Set<IdempotencyRecord>();
    public DbSet<PayPosPairing> PosPairings => Set<PayPosPairing>();
    public DbSet<PaySessionOption> SessionOptions => Set<PaySessionOption>();
    // DigiDollar on the merchant's own key (specs/035).
    public DbSet<DdKeySequence> DdKeySequences => Set<DdKeySequence>();
    public DbSet<DgbKeySequence> DgbKeySequences => Set<DgbKeySequence>();
    public DbSet<DdAddress> DdAddresses => Set<DdAddress>();
    // Public merchant map (specs/048).
    public DbSet<MapListing> MapListings => Set<MapListing>();
    public DbSet<MapPicture> MapPictures => Set<MapPicture>();
    public DbSet<MapPlace> MapPlaces => Set<MapPlace>();
    public DbSet<MapPlacePicture> MapPlacePictures => Set<MapPlacePicture>();
    public DbSet<MapReport> MapReports => Set<MapReport>();
    public DbSet<MapOperatorAction> MapOperatorActions => Set<MapOperatorAction>();
    public DbSet<MapSettings> MapSettings => Set<MapSettings>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<PayMerchant>(e =>
        {
            e.HasKey(m => m.Id);
            e.HasIndex(m => m.ApiKeyPrefix).IsUnique();
            e.HasIndex(m => m.DigiIdAddress);
            e.Property(m => m.DigiIdAddress).HasMaxLength(80);
            e.Property(m => m.DisplayName).HasMaxLength(120).IsRequired();
            e.Property(m => m.ApiKeyPrefix).HasMaxLength(32).IsRequired();
            e.Property(m => m.ApiKeyHash).HasMaxLength(128).IsRequired();
        });

        modelBuilder.Entity<PayStore>(e =>
        {
            e.HasKey(s => s.Id);
            e.HasIndex(s => s.MerchantId);
            e.Property(s => s.MerchantId).HasMaxLength(32).IsRequired();
            e.Property(s => s.Name).HasMaxLength(120).IsRequired();
            e.Property(s => s.Network).HasMaxLength(20).IsRequired();
            e.Property(s => s.Xpub).HasMaxLength(200);
            e.Property(s => s.ReceiveAddress).HasMaxLength(80);
            e.Property(s => s.DefaultCurrency).HasMaxLength(8);
            e.Property(s => s.BuyerChoiceEnabled).HasDefaultValue(true);
            e.Property(s => s.DdDonationAddress).HasMaxLength(120);
            e.Property(s => s.DdAccountKey).HasMaxLength(200);
            e.Property(s => s.DdKeyId).HasMaxLength(64);
            e.HasIndex(s => s.DdKeyId);
            e.Property(s => s.DgbKeyId).HasMaxLength(64);
            e.HasIndex(s => s.DgbKeyId);
        });

        modelBuilder.Entity<DdKeySequence>(e =>
        {
            e.ToTable("DdKeySequences");
            e.HasKey(k => k.Id);
            e.Property(k => k.Id).HasMaxLength(64);
            e.Property(k => k.Network).HasMaxLength(20).IsRequired();
        });

        modelBuilder.Entity<DgbKeySequence>(e =>
        {
            e.ToTable("DgbKeySequences");
            e.HasKey(k => k.Id);
            e.Property(k => k.Id).HasMaxLength(64);
        });

        modelBuilder.Entity<DdAddress>(e =>
        {
            e.ToTable("DdAddresses");
            e.HasKey(a => a.Address);
            e.Property(a => a.Address).HasMaxLength(128);
            e.Property(a => a.DdKeyId).HasMaxLength(64).IsRequired();
            e.Property(a => a.Kind).HasMaxLength(16).IsRequired();
            e.Property(a => a.StoreId).HasMaxLength(32).IsRequired();
            e.Property(a => a.SessionId).HasMaxLength(32);
            e.HasIndex(a => new { a.DdKeyId, a.Index }).IsUnique();
            e.HasIndex(a => a.SessionId);
            e.HasOne<DdKeySequence>().WithMany().HasForeignKey(a => a.DdKeyId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<PaySession>(e =>
        {
            e.HasKey(s => s.Id);
            e.HasIndex(s => s.MerchantId);
            e.HasIndex(s => s.StoreId);
            e.HasIndex(s => s.Status);
            e.HasIndex(s => s.Address);
            e.Property(s => s.MerchantId).HasMaxLength(32).IsRequired();
            e.Property(s => s.StoreId).HasMaxLength(32).IsRequired();
            e.Property(s => s.Address).HasMaxLength(80).IsRequired();
            e.Property(s => s.Label).HasMaxLength(200);
            e.Property(s => s.Memo).HasMaxLength(200);
            e.Property(s => s.FiatCurrency).HasMaxLength(10);
            e.Property(s => s.PaidTxid).HasMaxLength(80);
            e.Property(s => s.Source).HasMaxLength(32);
            e.Property(s => s.ShopperNote).HasMaxLength(60);
            // specs/045: a store's open storefront checkouts, and the expired ones whose address may be used again.
            e.HasIndex(s => new { s.StoreId, s.Source, s.Status, s.ExpiresAt });
            e.Property(s => s.RefundTxid).HasMaxLength(128);
            e.Property(s => s.RefundNote).HasMaxLength(512);
            // DigiDollar support. Currency defaults to "DGB" so existing rows
            // stay valid; AmountCentsDd is nullable and only populated for DD
            // sessions.
            e.Property(s => s.Currency).HasMaxLength(8).IsRequired().HasDefaultValue("DGB");
            e.Property(s => s.Simulated).HasDefaultValue(false);
            e.Property(s => s.BuyerChoice).HasDefaultValue(false);
            e.Property(s => s.ExtraCurrency).HasMaxLength(8);
            e.Property(s => s.ExtraTxid).HasMaxLength(128);
        });

        // specs/033: one row per currency a buyer-choice session can be paid in.
        modelBuilder.Entity<PaySessionOption>(e =>
        {
            e.ToTable("PaySessionOptions");
            e.HasKey(o => new { o.SessionId, o.Currency });
            e.Property(o => o.SessionId).HasMaxLength(32).IsRequired();
            e.Property(o => o.Currency).HasMaxLength(8).IsRequired();
            e.Property(o => o.Address).HasMaxLength(120).IsRequired();
            e.Property(o => o.UsdRate).HasPrecision(28, 10);
            e.HasIndex(o => o.Address);
            e.HasOne<PaySession>().WithMany().HasForeignKey(o => o.SessionId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<MerchantSession>(e =>
        {
            e.HasKey(s => s.Id);
            e.HasIndex(s => s.TokenPrefix).IsUnique();
            e.HasIndex(s => s.MerchantId);
            e.Property(s => s.MerchantId).HasMaxLength(32).IsRequired();
            e.Property(s => s.TokenPrefix).HasMaxLength(32).IsRequired();
            e.Property(s => s.TokenHash).HasMaxLength(128).IsRequired();
        });

        modelBuilder.Entity<PayApiKey>(e =>
        {
            e.HasKey(k => k.Id);
            e.HasIndex(k => k.Prefix).IsUnique();
            e.HasIndex(k => k.MerchantId);
            e.Property(k => k.MerchantId).HasMaxLength(32).IsRequired();
            e.Property(k => k.Prefix).HasMaxLength(32).IsRequired();
            e.Property(k => k.Hash).HasMaxLength(128).IsRequired();
            e.Property(k => k.Label).HasMaxLength(80);
            e.Property(k => k.Kind).HasMaxLength(16).IsRequired().HasDefaultValue(ApiKeyKind.Merchant);
            e.Property(k => k.StoreId).HasMaxLength(32);
        });

        modelBuilder.Entity<WebhookDelivery>(e =>
        {
            e.HasKey(d => d.Id);
            e.HasIndex(d => d.StoreId);
            e.HasIndex(d => new { d.StoreId, d.CreatedAt });
            e.Ignore(d => d.Success); // computed from StatusCode
            e.Property(d => d.StoreId).HasMaxLength(32).IsRequired();
            e.Property(d => d.SessionId).HasMaxLength(32);
            e.Property(d => d.EventName).HasMaxLength(60).IsRequired();
            e.Property(d => d.Url).HasMaxLength(500).IsRequired();
            e.Property(d => d.ResponseSnippet).HasMaxLength(2048);
            e.Property(d => d.ErrorMessage).HasMaxLength(500);
        });

        modelBuilder.Entity<AuditEvent>(e =>
        {
            e.HasKey(a => a.Id);
            e.HasIndex(a => new { a.MerchantId, a.CreatedAt });
            e.HasIndex(a => new { a.MerchantId, a.TargetType, a.TargetId });
            e.Property(a => a.MerchantId).HasMaxLength(32).IsRequired();
            e.Property(a => a.ActorType).HasMaxLength(16).IsRequired();
            e.Property(a => a.ActorId).HasMaxLength(80);
            e.Property(a => a.ActorIp).HasMaxLength(64);
            e.Property(a => a.Action).HasMaxLength(60).IsRequired();
            e.Property(a => a.TargetType).HasMaxLength(20).IsRequired();
            e.Property(a => a.TargetId).HasMaxLength(64).IsRequired();
            e.Property(a => a.Summary).HasMaxLength(512);
            e.Property(a => a.Metadata).HasMaxLength(2048);
        });

        modelBuilder.Entity<IdempotencyRecord>(e =>
        {
            e.HasKey(r => r.Id);
            // Scope: same key from two different merchants must not collide,
            // so the uniqueness constraint is composite. The CreatedAt index
            // serves the 24h sweep that prunes stale records.
            e.HasIndex(r => new { r.MerchantId, r.Key }).IsUnique();
            e.HasIndex(r => r.CreatedAt);
            e.Property(r => r.MerchantId).HasMaxLength(32).IsRequired();
            e.Property(r => r.Key).HasMaxLength(255).IsRequired();
            e.Property(r => r.SessionId).HasMaxLength(32).IsRequired();
        });

        modelBuilder.Entity<PayPosPairing>(e =>
        {
            e.HasKey(p => p.Id);
            // Unique: a freshly generated code that collides with a live one is rerolled.
            e.HasIndex(p => p.CodeHash).IsUnique();
            e.HasIndex(p => p.ExpiresAt);
            e.Property(p => p.Id).HasMaxLength(32);
            e.Property(p => p.CodeHash).HasMaxLength(64).IsRequired();
            e.Property(p => p.MerchantId).HasMaxLength(32).IsRequired();
            e.Property(p => p.StoreId).HasMaxLength(32).IsRequired();
            e.Property(p => p.StoreName).HasMaxLength(120).IsRequired();
            e.Property(p => p.MerchantName).HasMaxLength(120).IsRequired();
            e.Property(p => p.DeviceLabel).HasMaxLength(80).IsRequired();
            e.Property(p => p.KeyPrefix).HasMaxLength(32).IsRequired();
        });

        modelBuilder.Entity<MapListing>(e =>
        {
            e.ToTable("MapListings");
            e.HasKey(l => l.Id);
            e.HasIndex(l => l.StoreId).IsUnique();
            e.HasIndex(l => l.MerchantId);
            e.HasIndex(l => l.PublishedAt);
            e.HasIndex(l => l.ReviewedAt);
            e.Property(l => l.Id).HasMaxLength(32);
            e.Property(l => l.StoreId).HasMaxLength(32).IsRequired();
            e.Property(l => l.MerchantId).HasMaxLength(32).IsRequired();
            e.Property(l => l.Name).HasMaxLength(60).IsRequired();
            e.Property(l => l.Category).HasMaxLength(20).IsRequired();
            e.Property(l => l.Description).HasMaxLength(280);
            e.Property(l => l.Website).HasMaxLength(200);
            e.Property(l => l.Phone).HasMaxLength(30);
            e.Property(l => l.Hours).HasMaxLength(500);
            e.Property(l => l.TimeZone).HasMaxLength(60);
            e.Property(l => l.Country).HasMaxLength(2).IsRequired();
            e.Property(l => l.Address).HasMaxLength(200);
            e.Property(l => l.PublicAddress).HasMaxLength(200);
            e.Property(l => l.HiddenReason).HasMaxLength(280);
            e.Property(l => l.PicturesRefused).HasMaxLength(280);
            e.Property(l => l.ReplacesPlaceId).HasMaxLength(32);
            e.Property(l => l.Version).IsConcurrencyToken();
            e.HasOne<PayStore>().WithOne().HasForeignKey<MapListing>(l => l.StoreId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<MapPicture>(e =>
        {
            e.ToTable("MapPictures");
            e.HasKey(p => p.Id);
            e.HasIndex(p => new { p.ListingId, p.Kind }).IsUnique();
            e.Property(p => p.Id).HasMaxLength(32);
            e.Property(p => p.ListingId).HasMaxLength(32).IsRequired();
            e.Property(p => p.Kind).HasMaxLength(10).IsRequired();
            e.Property(p => p.Jpeg).IsRequired();
            e.HasOne<MapListing>().WithMany().HasForeignKey(p => p.ListingId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<MapPlacePicture>(e =>
        {
            e.ToTable("MapPlacePictures");
            e.HasKey(p => p.Id);
            e.HasIndex(p => new { p.PlaceId, p.Kind }).IsUnique();
            e.Property(p => p.Id).HasMaxLength(32);
            e.Property(p => p.PlaceId).HasMaxLength(32).IsRequired();
            e.Property(p => p.Kind).HasMaxLength(10).IsRequired();
            e.Property(p => p.Jpeg).IsRequired();
            e.HasOne<MapPlace>().WithMany().HasForeignKey(p => p.PlaceId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<MapPlace>(e =>
        {
            e.ToTable("MapPlaces");
            e.HasKey(p => p.Id);
            e.HasIndex(p => p.Status);
            e.Property(p => p.Id).HasMaxLength(32);
            e.Property(p => p.Name).HasMaxLength(60).IsRequired();
            e.Property(p => p.Category).HasMaxLength(20).IsRequired();
            e.Property(p => p.Website).HasMaxLength(200);
            e.Property(p => p.Country).HasMaxLength(2).IsRequired();
            e.Property(p => p.Address).HasMaxLength(200).IsRequired();
            e.Property(p => p.Town).HasMaxLength(200).IsRequired();
            e.Property(p => p.ProofUrl).HasMaxLength(500).IsRequired();
            e.Property(p => p.Status).HasMaxLength(16).IsRequired();
            e.Property(p => p.Version).IsConcurrencyToken();
        });

        modelBuilder.Entity<MapReport>(e =>
        {
            e.ToTable("MapReports");
            e.HasKey(r => r.Id);
            e.HasIndex(r => r.TargetId);
            e.HasIndex(r => r.ResolvedAt);
            // One open report per target and reason; repeats raise its count.
            e.HasIndex(r => new { r.TargetId, r.Reason }).IsUnique().HasFilter("\"ResolvedAt\" IS NULL");
            e.Property(r => r.Id).HasMaxLength(32);
            e.Property(r => r.TargetId).HasMaxLength(32).IsRequired();
            e.Property(r => r.Reason).HasMaxLength(20).IsRequired();
            // Room for 5 notes of 280 characters, escaped as JSON.
            e.Property(r => r.Notes).HasMaxLength(9000);
        });

        modelBuilder.Entity<MapOperatorAction>(e =>
        {
            e.ToTable("MapOperatorActions");
            e.HasKey(a => a.Id);
            e.HasIndex(a => a.TargetId);
            e.HasIndex(a => a.TargetMerchantId);
            e.Property(a => a.Id).HasMaxLength(32);
            e.Property(a => a.OperatorMerchantId).HasMaxLength(32).IsRequired();
            e.Property(a => a.Action).HasMaxLength(20).IsRequired();
            e.Property(a => a.TargetId).HasMaxLength(32);
            e.Property(a => a.TargetMerchantId).HasMaxLength(32);
            e.Property(a => a.Reason).HasMaxLength(280);
        });

        modelBuilder.Entity<MapSettings>(e =>
        {
            e.ToTable("MapSettings");
            e.HasKey(m => m.Id);
            e.Property(m => m.Id).ValueGeneratedNever();
        });
    }
}
