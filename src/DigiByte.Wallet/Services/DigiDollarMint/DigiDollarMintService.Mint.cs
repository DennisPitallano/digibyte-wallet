using DigiByte.Crypto.DigiDollar;
using DigiByte.Crypto.DigiDollar.Models;
using DigiByte.Crypto.KeyGeneration;
using DigiByte.Wallet.Models;
using NBitcoin;

namespace DigiByte.Wallet.Services.DigiDollarMint;

public sealed partial class DigiDollarMintService
{
    /// <summary>
    /// US2: one mint, under the store's gate. Order around the broadcast (contracts/mint-service.md): the owner index is saved
    /// before signing; the attempt, its reserved coins and the used change address are saved only after the node accepts it.
    /// A reject saves nothing but the advanced owner index, so that key is never used again.
    /// </summary>
    public async Task<MintResult> MintAsync(MintQuote quote, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(quote);
        if (Resolve() is not { } c) return new MintResult.Refused(NotSupported);
        if (DigiDollarConsensus.TierByIndex(quote.Tier) is null)
            return new MintResult.Refused(new MintRefusal(MintRefusalReason.UnknownTier));
        if (quote.AmountCents < c.Network.MinMintCents || quote.AmountCents > c.Network.MaxMintCents)
            return new MintResult.Refused(new MintRefusal(MintRefusalReason.AmountOutOfRange));

        var result = await Gated(() => MintLockedAsync(c, quote, ct), ct);
        if (result is MintResult.Minted) RaiseChanged();
        return result;
    }

    private async Task<MintResult> MintLockedAsync(Ctx c, MintQuote quote, CancellationToken ct)
    {
        // 1. The tip decides whether the quote is still usable (research R5); the clock is only the screen's ring. The tip comes
        // from the node's own estimate read, so a node that can't serve mints answers with its cause (FR-030) and a network
        // with no node API never reaches a broadcast (FR-003).
        var tipRead = await _api.GetCollateralEstimateAsync(quote.AmountCents, quote.Tier, ct);
        if (tipRead.Unavailable is { } down) return new MintResult.Unavailable(down);
        if (tipRead.Value is not { } estimate) return new MintResult.Unavailable(MintUnavailable.Unreachable);
        var buildHeight = estimate.Height;
        if (buildHeight > quote.UsableUntilHeight || buildHeight < quote.Height) return new MintResult.QuoteExpired();

        // 2. Coins: confirmed, unreserved, largest first, at most 400.
        var state = await LoadStateAsync(c);
        var reserved = Reserved(state);
        List<DdFeeUtxo> coins;
        try
        {
            coins = (await _fees.GetFeeUtxosAsync(ct))
                .Where(u => u.Confirmations >= 1 && !reserved.Contains(new DdOutpoint(u.Txid, (int)u.Vout)))
                .ToList();
        }
        catch (DdBackendUnavailableException) { return new MintResult.Unavailable(MintUnavailable.Unreachable); }
        var target = checked(quote.CollateralSats + DigiDollarConsensus.MinDdTxFee);
        switch (MintCoinSelector.Select(coins, target))
        {
            case MintCoinSelection.MergeNeeded m: return new MintResult.MergeNeeded(m.CoinCount, m.TotalSats);
            case MintCoinSelection.Insufficient i:
                return new MintResult.Refused(new MintRefusal(MintRefusalReason.InsufficientDgb, ShortfallSats: i.ShortfallSats));
        }

        // 3. The owner key, saved before anything is signed. Never one that already owns a vault (owner keys are never reused).
        var owner = await FreeOwnerIndexAsync(c, state, ct);
        state = owner.State;
        if (owner.Unavailable is { } ownerDown) return new MintResult.Unavailable(ownerDown);
        if (owner.Index is not int index)
            return new MintResult.Refused(new MintRefusal(MintRefusalReason.OwnerKeyGap));
        // The mint needs only the public owner key; the private one signs the redeem later.
        var (_, ownerXOnly) = c.Hd.DeriveOwnerKey(index);
        state = state with
        {
            Account = state.Account with { NextReceiveIndex = Math.Max(state.Account.NextReceiveIndex, index + 1) },
            Addresses = state.Addresses.Append(new DigiDollarAddress
            {
                WalletId = c.Session.WalletId,
                Address = c.Hd.GetAddress(c.Hd.Derive(DigiDollarChain.Receive, index)),
                Chain = DigiDollarChain.Receive,
                Index = index,
                Role = DigiDollarAddressRole.Owner,
                CreatedAt = _now(),
            }).ToList(),
        };
        await SaveAsync(c, state);

        // 4. Build: one more coin each time the exact fee falls short.
        var changeScript = await _fees.GetDgbChangeScriptAsync(ct);
        var changeAddress = changeScript.GetDestinationAddress(c.Network.Network);
        BuildResult.Built? built = null;
        IReadOnlyList<DdFeeUtxo> funding = [];
        for (var extra = 0; built is null; extra++)
        {
            switch (MintCoinSelector.Select(coins, target, extra))
            {
                case MintCoinSelection.MergeNeeded m: return new MintResult.MergeNeeded(m.CoinCount, m.TotalSats);
                case MintCoinSelection.Insufficient:
                    return new MintResult.Refused(new MintRefusal(MintRefusalReason.InsufficientDgb,
                        ShortfallSats: Math.Max(1, target - coins.Sum(x => x.ValueSats))));
                case MintCoinSelection.Selected s:
                    funding = s.Coins;
                    break;
            }

            var request = new MintRequest(quote.AmountCents, quote.Tier, buildHeight, ownerXOnly, quote.Source, quote.CollateralSats,
                funding.Select(u => new CoinInput(new OutPoint(uint256.Parse(u.Txid), u.Vout), u.ValueSats,
                    u.PrivateKey.PubKey.WitHash.ScriptPubKey)).ToList(),
                changeAddress, c.Network);
            switch (MintBuilder.Build(request))
            {
                case BuildResult.Built b:
                    built = b;
                    break;
                case BuildResult.Refused r when r.Reason == RefusalReasons.InsufficientFunds:
                    continue; // take one more coin
                case BuildResult.Refused r when MintCoinSelector.MeansMerge(r.Reason):
                    return new MintResult.MergeNeeded(coins.Count, coins.Sum(x => x.ValueSats));
                case BuildResult.Refused r when r.Reason == RefusalReasons.QuoteStale:
                    return new MintResult.QuoteExpired();
                case BuildResult.Refused r:
                    return new MintResult.Refused(new MintRefusal(MintRefusalReason.BuilderRefused, Code: r.Reason));
            }
        }

        // 5. Sign and broadcast.
        var signed = DigiDollarSigner.SignMint(built.Unsigned, built.SpentOutputs, funding.Select(u => u.PrivateKey).ToList());
        var raw = signed.ToHex();
        try
        {
            await _api.BroadcastAsync(raw, ct);
        }
        catch (DdApiException rejected)
        {
            return new MintResult.Rejected(rejected.Code);
        }
        catch (DdBackendUnavailableException)
        {
            // Unknown whether it went out: nothing is recorded, and the owner key, already saved as handed out, lets the vault
            // refresh find the vault if it did.
            return new MintResult.Unavailable(MintUnavailable.Unreachable);
        }

        // 6. Accepted: record the attempt and hold its coins.
        var tier = DigiDollarConsensus.TierByIndex(quote.Tier)!;
        var unlock = DigiDollarConsensus.UnlockHeight(buildHeight, tier);
        var attempt = new MintAttempt
        {
            Txid = signed.GetHash().ToString(),
            RawTxHex = raw,
            OwnerIndex = index,
            OwnerCoinType = c.Hd.CoinType,
            OwnerKeyHex = Convert.ToHexString(ownerXOnly).ToLowerInvariant(),
            AmountCents = quote.AmountCents,
            Tier = quote.Tier,
            CollateralSats = quote.CollateralSats,
            FeeSats = built.FeeSats,
            BuildHeight = buildHeight,
            UnlockHeight = unlock,
            LastMinableHeight = DigiDollarConsensus.LastMintableHeight(unlock, tier),
            SpentCoins = funding.Select(u => new DdOutpoint(u.Txid, (int)u.Vout)).ToList(),
            CreatedAt = _now(),
        };
        await SaveAsync(c, state with { MintAttempts = state.MintAttempts.Append(attempt).ToList() });
        if (built.DgbChangeSats is not null) await _fees.MarkDgbChangeUsedAsync();
        return new MintResult.Minted(attempt);
    }

    /// <summary>
    /// The next owner index whose key the node knows no vault for. This device's records alone can't tell: another device on
    /// the same seed may have minted with that key since this one last looked. A key that does own a vault is recorded as an
    /// owner key and counted as used, so the vault refresh lists its vaults, and the next index is tried. Null with no cause
    /// is the gap limit; a cause means the node could not answer, and then no key is chosen.
    /// </summary>
    private async Task<(int? Index, MintUnavailable? Unavailable, DigiDollarState State)> FreeOwnerIndexAsync(
        Ctx c, DigiDollarState state, CancellationToken ct)
    {
        var coin = c.Hd.CoinType;
        // Bounded: each found key raises the last used index, so the gap never closes; the bound only stops a node that
        // answers "owned" for every key.
        for (var tries = 0; tries <= OwnerKeyAllocator.Gap; tries++)
        {
            if (OwnerKeyAllocator.NextIndex(state, coin) is not int index) return (null, null, state);

            var key = OwnerKeyHex(c, index, coin);
            var read = await _api.GetVaultsByOwnerAsync([key], ct);
            if (read.Value is not { } answer) return (null, read.Unavailable ?? MintUnavailable.Unreachable, state);
            if (!answer.Vaults.TryGetValue(key, out var vaults) || vaults.Count == 0) return (index, null, state);

            state = RecordOwners(c, state, [(coin, index)]);
            state = state with
            {
                Account = state.Account with
                {
                    HighestUsedReceiveIndex = Math.Max(state.Account.HighestUsedReceiveIndex, index),
                },
            };
            await SaveAsync(c, state);
        }
        return (null, null, state);
    }
}
