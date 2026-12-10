using DigiByte.Wallet.Models;
using DigiByte.Wallet.Services.DigiDollarMint;

namespace DigiByte.Web.Services;

/// <summary>
/// Development only: adds four sample vaults (ready to redeem, open, redeem pending, redeemed) to the wallet's own vault
/// list, so the vault screens, the menu's Vaults count and Home's "vaults ready" badge can be checked without minting.
/// Used only when the app runs in Development and <c>DigiDollar:DevSampleVaults</c> is <c>true</c>
/// (see <see cref="ShouldUse"/>); never in a published build. Nothing is saved: the samples exist only in what this
/// service returns, and a sample vault can never be redeemed.
/// </summary>
public sealed class DevSampleVaults(IDigiDollarMintService inner) : IDigiDollarMintService
{
    /// <summary>The config key that turns the samples on in Development.</summary>
    public const string ConfigKey = "DigiDollar:DevSampleVaults";

    /// <summary>Every sample vault's mint txid starts with this, so one is never mistaken for a real vault.</summary>
    public const string TxidPrefix = "dddddddd";

    /// <summary>True only in Development with the setting on.</summary>
    public static bool ShouldUse(bool isDevelopment, string? setting) =>
        isDevelopment && string.Equals(setting, "true", StringComparison.OrdinalIgnoreCase);

    public static bool IsSample(VaultKey key) => key.MintTxid.StartsWith(TxidPrefix, StringComparison.Ordinal);

    /// <summary>The samples, placed relative to <paramref name="height"/> (the chain tip; a made-up one when 0).</summary>
    public static IReadOnlyList<Vault> Samples(int height)
    {
        var h = height > 0 ? height : 20_000_000;
        return
        [
            Sample(h, 1, VaultState.Unlockable, collateralSats: 8_600_000_000_000, principalCents: 10_000, tier: 0,
                mintHeight: h - 280, unlockHeight: h - 40, progress: 100),
            Sample(h, 2, VaultState.Open, collateralSats: 25_000_000_000_000, principalCents: 50_000, tier: 1,
                mintHeight: h - 2_000, unlockHeight: h + 3_760, progress: 35),
            Sample(h, 3, VaultState.RedeemPending, collateralSats: 4_300_000_000_000, principalCents: 5_000, tier: 0,
                mintHeight: h - 9_000, unlockHeight: h - 8_760, progress: 100) with { PendingRedeemTxid = Txid(13) },
            Sample(h, 4, VaultState.Redeemed, collateralSats: 4_300_000_000_000, principalCents: 5_000, tier: 0,
                mintHeight: h - 20_000, unlockHeight: h - 19_760, progress: 100) with
                { RedeemTxid = Txid(14), RedeemHeight = h - 19_700 },
        ];
    }

    private static Vault Sample(int h, int n, VaultState state, long collateralSats, long principalCents, int tier, int mintHeight,
        int unlockHeight, int progress) => new()
    {
        MintTxid = Txid(n),
        CollateralVout = 0,
        State = state,
        CollateralSats = collateralSats,
        PrincipalCents = principalCents,
        Tier = tier,
        MintHeight = mintHeight,
        UnlockHeight = unlockHeight,
        BlocksToUnlock = Math.Max(0, unlockHeight - h),
        ProgressPercent = progress,
        MintTime = DateTimeOffset.UtcNow.AddSeconds(-(h - mintHeight) * 15.0), // a block every 15 seconds
        MintPriceMicroUsd = 2_300, // about today's price, so no sample shows a made-up gain or loss
        OwnerKeyHex = new string('e', 60) + n.ToString("x4"),
        OwnerIndex = 9_000 + n,
        OwnerCoinType = 20,
    };

    private static string Txid(int n) => TxidPrefix + new string('0', 52) + n.ToString("x4");

    private VaultList WithSamples(VaultList list)
    {
        var samples = Samples(list.Height);
        return list with { Vaults = [.. samples, .. list.Vaults.Where(v => !IsSample(v.Key))] };
    }

    public async Task<VaultList> GetVaultsAsync(CancellationToken ct = default) => WithSamples(await inner.GetVaultsAsync(ct));

    public async Task<VaultList> RefreshVaultsAsync(CancellationToken ct = default) => WithSamples(await inner.RefreshVaultsAsync(ct));

    public async Task<VaultList> RestoreVaultsAsync(IProgress<VaultRestoreProgress>? progress = null, CancellationToken ct = default) =>
        WithSamples(await inner.RestoreVaultsAsync(progress, ct));

    public async Task<VaultList> RemoveCoreWatchAsync(string id, CancellationToken ct = default) =>
        WithSamples(await inner.RemoveCoreWatchAsync(id, ct));

    public MintTotals GetTotals()
    {
        var real = inner.GetTotals();
        var extra = VaultTracker.Totals(Samples(0));
        return new MintTotals(real.DgbLockedSats + extra.DgbLockedSats, real.DdMintedCents + extra.DdMintedCents);
    }

    /// <summary>A sample is never redeemed: it is refused before anything is built or signed.</summary>
    public Task<RedeemPrepResult> PrepareRedeemAsync(VaultKey vault, CancellationToken ct = default) => IsSample(vault)
        ? Task.FromResult<RedeemPrepResult>(new RedeemPrepResult.Refused(
            new MintRefusal(MintRefusalReason.BuilderRefused, Code: "dev-sample-vault")))
        : inner.PrepareRedeemAsync(vault, ct);

    public Task<RedeemResult> RedeemAsync(PreparedRedeem redeem, CancellationToken ct = default) => inner.RedeemAsync(redeem, ct);

    public Task SetReminderAsync(VaultKey vault, bool enabled, CancellationToken ct = default) =>
        IsSample(vault) ? Task.CompletedTask : inner.SetReminderAsync(vault, enabled, ct);

    public Task<bool> IsReminderOnAsync(VaultKey vault, CancellationToken ct = default) =>
        IsSample(vault) ? Task.FromResult(true) : inner.IsReminderOnAsync(vault, ct);

    public Task<QuoteResult> GetQuoteAsync(long amountCents, int tier, CancellationToken ct = default, IProgress<QuotePhase>? progress = null) =>
        inner.GetQuoteAsync(amountCents, tier, ct, progress);

    public Task<MintResult> MintAsync(MintQuote quote, CancellationToken ct = default) => inner.MintAsync(quote, ct);
    public Task<MintAttempt?> GetLatestMintAttemptAsync(CancellationToken ct = default) => inner.GetLatestMintAttemptAsync(ct);
    public Task<long> GetPendingRedeemBurnCentsAsync(CancellationToken ct = default) => inner.GetPendingRedeemBurnCentsAsync(ct);
    public Task<bool> GetLabsMintEnabledAsync(CancellationToken ct = default) => inner.GetLabsMintEnabledAsync(ct);
    public Task SetLabsMintEnabledAsync(bool enabled, CancellationToken ct = default) => inner.SetLabsMintEnabledAsync(enabled, ct);
    public Task<IReadOnlyList<Vault>> TakeDueRemindersAsync(CancellationToken ct = default) => inner.TakeDueRemindersAsync(ct);
    public Task<CoreWatchResult> AddCoreWatchAsync(string coreOutput, CancellationToken ct = default) => inner.AddCoreWatchAsync(coreOutput, ct);
    public Task<IReadOnlyList<CoreWatch>> GetCoreWatchesAsync(CancellationToken ct = default) => inner.GetCoreWatchesAsync(ct);

    public event Action? Changed
    {
        add => inner.Changed += value;
        remove => inner.Changed -= value;
    }
}
