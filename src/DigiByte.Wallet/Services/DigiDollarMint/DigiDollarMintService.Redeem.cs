using DigiByte.Crypto.DigiDollar;
using DigiByte.Crypto.DigiDollar.Models;
using DigiByte.Crypto.KeyGeneration;
using DigiByte.Wallet.Models;
using NBitcoin;

namespace DigiByte.Wallet.Services.DigiDollarMint;

public sealed partial class DigiDollarMintService
{
    /// <summary>The most DGB coins one redeem's fee takes.</summary>
    public const int MaxRedeemFeeInputs = 50;

    private const int MaxAddressesPerRequest = 200;

    /// <summary>A redeem built but not signed: what the user sees, and what signing needs.</summary>
    private sealed record RedeemPlan(PreparedRedeem Prepared, BuildResult.Built Built, Vault Vault,
        IReadOnlyList<DigiDollarUtxo> DdInputs, IReadOnlyList<DdFeeUtxo> FeeInputs);

    /// <summary>A plan, or the result to return instead.</summary>
    private sealed record PlanOutcome(RedeemPlan? Plan, MintRefusal? Refusal, MintUnavailable? Unavailable);

    /// <summary>
    /// US5: what a redeem of <paramref name="vaultKey"/> will do, from the node's <c>redeem-needs</c>, before anything is
    /// signed (FR-023–026). Nothing is saved. The collateral destination is the wallet's own; no caller picks it.
    /// </summary>
    public async Task<RedeemPrepResult> PrepareRedeemAsync(VaultKey vaultKey, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(vaultKey);
        if (Resolve() is not { } c) return new RedeemPrepResult.Refused(NotSupported);
        return await Gated<RedeemPrepResult>(async () =>
        {
            var state = await LoadStateAsync(c);
            if (FindVault(state, vaultKey) is not { } vault)
            {
                return await UnknownVaultAsync(vaultKey, ct) is { } cause
                    ? new RedeemPrepResult.Unavailable(cause)
                    : new RedeemPrepResult.Refused(new MintRefusal(MintRefusalReason.NotMined));
            }
            if (state.PendingRedeems.Any(r => r.Vault == vaultKey))
                return new RedeemPrepResult.Refused(new MintRefusal(MintRefusalReason.RedeemPending));

            var (figures, height, refusal, down) = await ReadFiguresAsync(vault, ct);
            if (down is not null) return new RedeemPrepResult.Unavailable(down);
            if (refusal is not null) return new RedeemPrepResult.Refused(refusal);

            var sizing = (await _fees.GetDgbChangeScriptAsync(ct)).GetDestinationAddress(c.Network.Network)!;
            var outcome = await PlanAsync(c, state, vault, figures!, height, sizing, sizing, ct);
            return outcome.Plan is { } plan ? new RedeemPrepResult.Prepared(plan.Prepared)
                : outcome.Unavailable is { } u ? new RedeemPrepResult.Unavailable(u)
                : new RedeemPrepResult.Refused(outcome.Refusal!);
        }, ct);
    }

    /// <summary>
    /// US5: sign and broadcast a prepared redeem, under the gate. The user signs exactly what they saw: if the burn, the fee
    /// or the collateral would differ now, the new figures come back as <see cref="RedeemResult.RequirementChanged"/> to
    /// confirm again (FR-027, FR-028). The pending redeem and its reservations are saved only after the node accepts it.
    /// </summary>
    public async Task<RedeemResult> RedeemAsync(PreparedRedeem redeem, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(redeem);
        if (Resolve() is not { } c) return new RedeemResult.Refused(NotSupported);
        var result = await Gated(() => RedeemLockedAsync(c, redeem, ct), ct);
        if (result is RedeemResult.Sent) RaiseChanged();
        return result;
    }

    private async Task<RedeemResult> RedeemLockedAsync(Ctx c, PreparedRedeem prepared, CancellationToken ct)
    {
        var state = await LoadStateAsync(c);
        if (FindVault(state, prepared.Vault) is not { } vault)
        {
            return await UnknownVaultAsync(prepared.Vault, ct) is { } cause
                ? new RedeemResult.Unavailable(cause)
                : new RedeemResult.Refused(new MintRefusal(MintRefusalReason.NotMined));
        }
        if (state.PendingRedeems.Any(r => r.Vault == prepared.Vault))
            return new RedeemResult.Refused(new MintRefusal(MintRefusalReason.RedeemPending));

        // 1. The node's figures now: the tip, and the cause if it can't serve redeems (FR-030). FR-027 requires this read once
        // more than 4 blocks have passed; reading it every time also catches a burn that rose sooner, before a doomed broadcast.
        var (figures, tip, refusal, down) = await ReadFiguresAsync(vault, ct);
        if (down is not null) return new RedeemResult.Unavailable(down);
        if (refusal is not null) return new RedeemResult.Refused(refusal);

        // 2. Plan again on the current coins, sized with a placeholder script so no change index is spent on a mismatch.
        var sizing = (await _fees.GetDgbChangeScriptAsync(ct)).GetDestinationAddress(c.Network.Network)!;
        var check = await PlanAsync(c, state, vault, figures!, tip, sizing, sizing, ct);
        if (check.Plan is not { } planned) return Fail(check);
        if (!SameFigures(planned.Prepared, prepared)) return new RedeemResult.RequirementChanged(planned.Prepared);

        // 3. The real destinations: the collateral and the fee change each go to a fresh internal-chain script.
        var scripts = await _fees.GetFreshInternalScriptsAsync(2, ct);
        var collateralTo = scripts[0].GetDestinationAddress(c.Network.Network)!;
        var changeTo = scripts[1].GetDestinationAddress(c.Network.Network)!;
        var built = Build(planned, figures!, tip, collateralTo, changeTo, c.Network);
        if (built is not BuildResult.Built final)
            return new RedeemResult.Refused(new MintRefusal(MintRefusalReason.BuilderRefused, Code: ((BuildResult.Refused)built).Reason));
        if (final.FeeSats != prepared.FeeSats) return new RedeemResult.RequirementChanged(planned.Prepared with { FeeSats = final.FeeSats });

        // 4. Sign: the owner key on the collateral's script path, the DigiDollar keys, the fee coins' keys.
        var signed = Sign(c, state, planned with { Built = final });
        var raw = signed.ToHex();
        try
        {
            await _api.BroadcastAsync(raw, ct);
        }
        catch (DdApiException rejected) when (RedeemPlanner.MeansRequirementChanged(rejected.Code))
        {
            // The burn rose with the network's health. Nothing was saved, so nothing is held; show the new burn.
            var (fresh, height, refusedNow, downNow) = await ReadFiguresAsync(vault, ct);
            if (downNow is not null) return new RedeemResult.Unavailable(downNow);
            if (refusedNow is not null) return new RedeemResult.Refused(refusedNow);
            var again = await PlanAsync(c, state, vault, fresh!, Math.Max(tip, height), sizing, sizing, ct);
            return again.Plan is { } p ? new RedeemResult.RequirementChanged(p.Prepared) : Fail(again);
        }
        catch (DdApiException rejected)
        {
            return new RedeemResult.Rejected(rejected.Code);
        }
        catch (DdBackendUnavailableException)
        {
            return new RedeemResult.Unavailable(MintUnavailable.Unreachable);
        }

        // 5. Accepted: record it and hold its coins until the node shows the vault redeemed.
        var pending = new PendingRedeem
        {
            Txid = signed.GetHash().ToString(),
            RawTxHex = raw,
            Vault = prepared.Vault,
            BurnCents = planned.Prepared.BurnCents,
            ReservedDdInputs = planned.DdInputs.Select(u => new DdOutpoint(u.Txid, u.Vout)).ToList(),
            ReservedFeeInputs = planned.FeeInputs.Select(u => new DdOutpoint(u.Txid, (int)u.Vout)).ToList(),
            BroadcastHeight = tip,
        };
        await SaveAsync(c, state with { PendingRedeems = state.PendingRedeems.Append(pending).ToList() });
        return new RedeemResult.Sent(pending);
    }

    private static RedeemResult Fail(PlanOutcome o) =>
        o.Unavailable is { } u ? new RedeemResult.Unavailable(u) : new RedeemResult.Refused(o.Refusal!);

    private static bool SameFigures(PreparedRedeem now, PreparedRedeem then) =>
        now.BurnCents == then.BurnCents && now.RequiredBurnCents == then.RequiredBurnCents && now.FeeSats == then.FeeSats
        && now.CollateralReturnSats == then.CollateralReturnSats && now.DdChangeCents == then.DdChangeCents;

    /// <summary>
    /// A vault this wallet hasn't listed: still ask the node, so a network with no node API (or a node that can't answer)
    /// says so (FR-003, FR-030) rather than "not mined". Null when the node answered.
    /// </summary>
    private async Task<MintUnavailable?> UnknownVaultAsync(VaultKey key, CancellationToken ct) =>
        (await _api.GetRedeemNeedsAsync(key.MintTxid, key.CollateralVout, ct)).Unavailable;

    private static Vault? FindVault(DigiDollarState state, VaultKey key) =>
        VaultTracker.Compose(state).FirstOrDefault(v => v.Key == key);

    /// <summary>The node's figures for a vault, checked (research R8).</summary>
    private async Task<(RedeemFigures? Figures, int Height, MintRefusal? Refusal, MintUnavailable? Down)> ReadFiguresAsync(
        Vault vault, CancellationToken ct)
    {
        var read = await _api.GetRedeemNeedsAsync(vault.MintTxid, vault.CollateralVout, ct);
        if (read.Unavailable is { } down) return (null, 0, null, down);
        if (read.Problem is { } problem)
        {
            return problem == "vault_not_found"
                ? (null, 0, new MintRefusal(MintRefusalReason.NotMined), null)
                : (null, 0, null, MintUnavailable.Unreachable);
        }

        var needs = read.Value!;
        var (figures, refusal) = RedeemPlanner.Check(needs, vault.PrincipalCents);
        return (figures, needs.Height, refusal, null);
    }

    /// <summary>
    /// Choose the DigiDollar to burn and the DGB for the fee, then build (unsigned). Only confirmed outputs on the wallet's own
    /// DigiDollar addresses that nothing pending holds; fee coins confirmed and unreserved, largest first.
    /// </summary>
    private async Task<PlanOutcome> PlanAsync(Ctx c, DigiDollarState state, Vault vault, RedeemFigures figures, int tip,
        BitcoinAddress collateralTo, BitcoinAddress changeTo, CancellationToken ct)
    {
        var reserved = Reserved(state);
        var own = state.Addresses.Select(a => a.Address).ToHashSet(StringComparer.Ordinal);

        // DigiDollar to burn.
        var utxos = new List<DigiDollarUtxo>();
        try
        {
            foreach (var chunk in own.Order(StringComparer.Ordinal).Chunk(MaxAddressesPerRequest))
                foreach (var list in (await _api.GetUtxosAsync(chunk, 1, ct)).Values) utxos.AddRange(list);
        }
        catch (DdBackendUnavailableException)
        {
            return new PlanOutcome(null, null, MintUnavailable.Unreachable);
        }
        var spendable = utxos
            .Where(u => u.IsSpendable && own.Contains(u.Address) && !reserved.Contains(new DdOutpoint(u.Txid, u.Vout)))
            .DistinctBy(u => (u.Txid, u.Vout))
            .ToList();
        if (RedeemPlanner.SelectDd(spendable, figures.RequiredBurnCents, c.Network.MinOutputCents, out var shortfall) is not { } pick)
            return new PlanOutcome(null, new MintRefusal(MintRefusalReason.InsufficientDd, ShortfallCents: shortfall,
                RequiredCents: figures.RequiredBurnCents, Health: figures.Health), null);

        // DGB for the fee: the collateral can't pay it.
        List<DdFeeUtxo> feeCoins;
        try
        {
            feeCoins = (await _fees.GetFeeUtxosAsync(ct))
                .Where(u => u.Confirmations >= 1 && !reserved.Contains(new DdOutpoint(u.Txid, (int)u.Vout)))
                .OrderByDescending(u => u.ValueSats)
                .ToList();
        }
        catch (DdBackendUnavailableException)
        {
            return new PlanOutcome(null, null, MintUnavailable.Unreachable);
        }
        if (feeCoins.Count == 0) return new PlanOutcome(null, new MintRefusal(MintRefusalReason.NoFeeCoins), null);

        for (var count = 1; count <= Math.Min(feeCoins.Count, MaxRedeemFeeInputs); count++)
        {
            var plan = new RedeemPlan(null!, null!, vault, pick.Inputs, feeCoins.Take(count).ToList());
            switch (Build(plan, figures, tip, collateralTo, changeTo, c.Network, pick.ExtraBurnCents))
            {
                case BuildResult.Built built:
                    var burn = figures.RequiredBurnCents + pick.ExtraBurnCents;
                    var prepared = new PreparedRedeem
                    {
                        Vault = vault.Key,
                        BurnCents = burn,
                        RequiredBurnCents = figures.RequiredBurnCents,
                        Emergency = figures.Emergency,
                        ErrRatioBps = figures.ErrRatioBps,
                        Health = figures.Health,
                        FeeSats = built.FeeSats,
                        CollateralReturnSats = vault.CollateralSats,
                        DdChangeCents = built.DdChangeCents ?? 0,
                        DdInputs = pick.Inputs.Select(u => new RedeemDdInput(u.Txid, u.Vout, u.Address, u.AmountCents, u.ScriptPubKey)).ToList(),
                        FeeInputs = plan.FeeInputs.Select(u => new RedeemFeeInput(u.Txid, (int)u.Vout, u.ValueSats)).ToList(),
                        ComputedAtHeight = tip,
                    };
                    return new PlanOutcome(plan with { Prepared = prepared, Built = built }, null, null);
                case BuildResult.Refused r when r.Reason == RefusalReasons.InsufficientFeeInputs:
                    continue;
                case BuildResult.Refused r when r.Reason == RefusalReasons.NotUnlocked:
                    return new PlanOutcome(null, new MintRefusal(MintRefusalReason.NotUnlocked), null);
                case BuildResult.Refused r:
                    return new PlanOutcome(null, new MintRefusal(MintRefusalReason.BuilderRefused, Code: r.Reason), null);
            }
        }
        return new PlanOutcome(null, new MintRefusal(MintRefusalReason.NoFeeCoins), null);
    }

    private static BuildResult Build(RedeemPlan plan, RedeemFigures figures, int tip, BitcoinAddress collateralTo,
        BitcoinAddress changeTo, DigiDollarNetwork network, long? extraBurn = null)
    {
        var v = plan.Vault;
        var facts = new VaultFacts(uint256.Parse(v.MintTxid), new OutPoint(uint256.Parse(v.MintTxid), v.CollateralVout),
            v.CollateralSats, v.PrincipalCents, v.Tier, v.UnlockHeight, v.OwnerKeyHex,
            // The builder doesn't read the mint's DigiDollar output; the owner key places any change.
            new DdOutputRef(1, v.OwnerKeyHex, v.PrincipalCents), network);
        var request = new RedeemRequest(facts, tip, figures.Health, figures.RequiredBurnCents,
            plan.DdInputs.Select(u => new DdCoinInput(new OutPoint(uint256.Parse(u.Txid), u.Vout), u.ValueSats,
                Script.FromHex(u.ScriptPubKey), u.AmountCents)).ToList(),
            plan.FeeInputs.Select(u => new CoinInput(new OutPoint(uint256.Parse(u.Txid), u.Vout), u.ValueSats,
                u.PrivateKey.PubKey.WitHash.ScriptPubKey)).ToList(),
            collateralTo, changeTo, network,
            extraBurn ?? plan.Prepared?.ExtraBurnCents ?? 0);
        return RedeemBuilder.Build(request);
    }

    private static Transaction Sign(Ctx c, DigiDollarState state, RedeemPlan plan)
    {
        var v = plan.Vault;
        var ownerHd = v.OwnerCoinType == c.Hd.CoinType ? c.Hd : c.Hd.WithCoinType(v.OwnerCoinType);
        var (ownerKey, ownerXOnly) = ownerHd.DeriveOwnerKey(v.OwnerIndex);
        var ddKeys = plan.DdInputs.Select(u =>
        {
            var record = state.Addresses.First(a => string.Equals(a.Address, u.Address, StringComparison.Ordinal));
            var hd = record.CoinType is int coin ? c.Hd.WithCoinType(coin) : c.Hd;
            return hd.Derive(record.Chain, record.Index).PrivateKey;
        }).ToList();
        return DigiDollarSigner.SignRedeem(plan.Built.Unsigned, plan.Built.SpentOutputs,
            CollateralScript.For(v.UnlockHeight, v.PrincipalCents, ownerXOnly), ownerKey, ddKeys,
            plan.FeeInputs.Select(u => u.PrivateKey).ToList());
    }
}
