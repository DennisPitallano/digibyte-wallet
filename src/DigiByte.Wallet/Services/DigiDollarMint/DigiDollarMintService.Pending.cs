using DigiByte.Wallet.Models;

namespace DigiByte.Wallet.Services.DigiDollarMint;

// Calls whose user stories are not built yet (spec 016 tasks Phases 4-9). Each moves to its own file with its tests.
public sealed partial class DigiDollarMintService
{
    public Task<QuoteResult> GetQuoteAsync(long amountCents, int tier, CancellationToken ct = default) => throw new NotImplementedException();

    public Task<MintResult> MintAsync(MintQuote quote, CancellationToken ct = default) => throw new NotImplementedException();

    public Task<VaultList> GetVaultsAsync(CancellationToken ct = default) => throw new NotImplementedException();

    public Task<VaultList> RefreshVaultsAsync(CancellationToken ct = default) => throw new NotImplementedException();

    public Task<VaultList> RestoreVaultsAsync(IProgress<VaultRestoreProgress>? progress = null, CancellationToken ct = default) =>
        throw new NotImplementedException();

    public Task<RedeemPrepResult> PrepareRedeemAsync(VaultKey vault, CancellationToken ct = default) => throw new NotImplementedException();

    public Task<RedeemResult> RedeemAsync(PreparedRedeem redeem, CancellationToken ct = default) => throw new NotImplementedException();

    public Task SetReminderAsync(VaultKey vault, bool enabled, CancellationToken ct = default) => throw new NotImplementedException();

    public Task<IReadOnlyList<Vault>> TakeDueRemindersAsync(CancellationToken ct = default) => throw new NotImplementedException();
}
