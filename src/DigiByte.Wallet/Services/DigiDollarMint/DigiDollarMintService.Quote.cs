using DigiByte.Crypto.DigiDollar;
using DigiByte.Crypto.DigiDollar.Models;
using DigiByte.Wallet.Models;

namespace DigiByte.Wallet.Services.DigiDollarMint;

public sealed partial class DigiDollarMintService
{
    /// <summary>
    /// US1: amount and tier are checked before any node call; the node's estimate is checked locally by
    /// <see cref="CollateralCalculator.CheckQuote"/>; a quote is never cached or taken from another source (FR-004–FR-006).
    /// </summary>
    public async Task<QuoteResult> GetQuoteAsync(long amountCents, int tier, CancellationToken ct = default)
    {
        if (Resolve() is not { } c) return new QuoteResult.Refused(NotSupported);
        if (amountCents < c.Network.MinMintCents || amountCents > c.Network.MaxMintCents)
            return new QuoteResult.Refused(new MintRefusal(MintRefusalReason.AmountOutOfRange));
        if (DigiDollarConsensus.TierByIndex(tier) is not { } lockTier)
            return new QuoteResult.Refused(new MintRefusal(MintRefusalReason.UnknownTier));

        var read = await _api.GetCollateralEstimateAsync(amountCents, tier, ct);
        if (read.Unavailable is { } cause) return new QuoteResult.Unavailable(cause);
        if (read.Value is not { } estimate) return new QuoteResult.NoQuote(read.Problem ?? "missing_field");
        // The node must answer the question asked; an estimate for another amount or tier is never used.
        if (estimate.PrincipalCents != amountCents || estimate.Tier != tier) return new QuoteResult.NoQuote("quote_mismatch");

        switch (CollateralCalculator.CheckQuote(estimate))
        {
            case NoQuote no:
                return new QuoteResult.NoQuote(no.Reason);
            case CollateralQuote checkedQuote:
                var fee = DigiDollarConsensus.MinDdTxFee; // shown before build; the builder reports the actual fee
                var total = checked(checkedQuote.WalletSats + fee);
                long available;
                try { available = await SpendableDgbAsync(c, ct); }
                catch (DdBackendUnavailableException) { return new QuoteResult.Unavailable(MintUnavailable.Unreachable); }
                var unlock = DigiDollarConsensus.UnlockHeight(checkedQuote.Height, lockTier);
                return new QuoteResult.Quoted(new MintQuote(
                    amountCents, tier, checkedQuote.WalletSats, fee, total, unlock,
                    _now().AddSeconds((double)(unlock - checkedQuote.Height) * SecondsPerBlock),
                    checkedQuote.PriceMicroUsd, checkedQuote.Health, checkedQuote.Height, checkedQuote.UsableUntilHeight,
                    available >= total, Math.Max(0, total - available), checkedQuote));
            default:
                return new QuoteResult.NoQuote("unavailable");
        }
    }

    /// <summary>Confirmed DGB coins no pending send, mint attempt or redeem holds (FR-007, research R3).</summary>
    private async Task<List<DdFeeUtxo>> SpendableCoinsAsync(Ctx c, CancellationToken ct)
    {
        var reserved = await Gated(async () => Reserved(await LoadStateAsync(c)), ct);
        var coins = await _fees.GetFeeUtxosAsync(ct);
        return coins.Where(u => u.Confirmations >= 1 && !reserved.Contains(new DdOutpoint(u.Txid, (int)u.Vout))).ToList();
    }

    private async Task<long> SpendableDgbAsync(Ctx c, CancellationToken ct)
    {
        long sum = 0;
        foreach (var coin in await SpendableCoinsAsync(c, ct)) sum = sum > long.MaxValue - coin.ValueSats ? long.MaxValue : sum + coin.ValueSats;
        return sum;
    }
}
