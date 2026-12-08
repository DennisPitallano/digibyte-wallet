using DigiByte.Crypto.DigiDollar.Models;
using DigiByte.Crypto.Transactions;
using NBitcoin;

namespace DigiByte.Crypto.DigiDollar;

/// <summary>
/// Builds an unsigned DigiDollar redeem exactly as DigiByte Core's <c>BuildRedemptionTransaction</c> shapes it
/// (spec 015 US2, research R4; <c>src/digidollar/txbuilder.cpp:1225–1440</c> @ v9.26.7):
/// <list type="number">
/// <item>Version <c>0x0770 | (3 &lt;&lt; 24)</c>, <c>nLockTime</c> = the vault's unlock height.</item>
/// <item>Inputs: the collateral, then the DigiDollar inputs (both sequence <c>0xFFFFFFFE</c>), then the fee coins
/// (<c>0xFFFFFFFF</c>).</item>
/// <item>Outputs: the full collateral to the destination; when there's DigiDollar change, a zero-value DigiDollar output to
/// the owner key tweaked and <c>OP_RETURN "DD" 3 &lt;change&gt;</c>; then fee change of at least 1,000 sats.</item>
/// <item>Fee = <c>max(calculated, 0.1 DGB)</c>, worked out before the fee change is added, paid from the fee coins only.</item>
/// </list>
/// A change address is required (spec acceptance 8), unlike Core, which falls back to the collateral destination.
/// The required burn must equal <see cref="EmergencyBurnCalculator.Required"/> (FR-022a). Pure (FR-012).
/// </summary>
public static class RedeemBuilder
{
    private static readonly Sequence VaultSequence = new(0xFFFFFFFE);

    public static BuildResult Build(RedeemRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Network);
        ArgumentNullException.ThrowIfNull(request.Vault);
        var n = request.Network;
        var vault = request.Vault;

        if (!ReferenceEquals(vault.Network, n))
            return Refuse(RefusalReasons.WrongNetwork, "The vault is on another network.");
        if (DigiDollarConsensus.TierByIndex(vault.Tier) is null)
            return Refuse(RefusalReasons.UnknownTier, $"Tier {vault.Tier} is not a lock tier.");
        if (request.BuildHeight < vault.UnlockHeight)
            return Refuse(RefusalReasons.NotUnlocked, $"The vault unlocks at height {vault.UnlockHeight}.");

        var principal = vault.PrincipalCents;
        if (request.RequiredBurnCents > EmergencyBurnCalculator.Cap(principal))
            return Refuse(RefusalReasons.BurnAboveCap, "The burn is above 125% of the principal.");
        var expectedBurn = EmergencyBurnCalculator.Required(principal, request.Health);
        if (request.RequiredBurnCents != expectedBurn)
            return Refuse(RefusalReasons.BurnMismatch, $"At health {request.Health}% the burn is {expectedBurn} cents.");

        if (request.ExtraBurnCents < 0 || request.ExtraBurnCents >= n.MinOutputCents)
            return Refuse(RefusalReasons.BurnMismatch, $"An extra burn must be below {n.MinOutputCents} cents.");
        var burn = request.RequiredBurnCents + request.ExtraBurnCents;

        var dd = request.DdInputs ?? [];
        var ddIn = dd.Sum(d => d.AmountCents);
        if (dd.Count == 0 || dd.Any(d => d.AmountCents <= 0) || ddIn < burn)
            return Refuse(RefusalReasons.DdInputsShort, "The DigiDollar inputs don't cover the burn.");
        var ddChange = ddIn - burn;
        if (ddChange > 0 && ddChange < n.MinOutputCents)
            return Refuse(RefusalReasons.DdChangeBelowMinimum, $"DigiDollar change must be 0 or at least {n.MinOutputCents} cents.");

        var fees = request.FeeCoins ?? [];
        if (fees.Count == 0)
            return Refuse(RefusalReasons.InsufficientFeeInputs, "At least one fee coin is required.");
        if (fees.Any(c => !SingleKey.IsSupported(c.ScriptPubKey)) || dd.Any(d => !d.ScriptPubKey.IsScriptType(ScriptType.Taproot)))
            return Refuse(RefusalReasons.MultisigNotSupported, "Only single-key coins can be spent.");

        if (request.CollateralDestination is null || request.CollateralDestination.Network != n.Network)
            return Refuse(RefusalReasons.WrongNetwork, "The collateral destination is for another network.");
        if (request.ChangeAddress is null)
            return Refuse(RefusalReasons.NoChangeAddress, "A DGB change address is required.");
        if (request.ChangeAddress.Network != n.Network)
            return Refuse(RefusalReasons.WrongNetwork, "The change address is for another network.");

        var outpoints = new[] { vault.CollateralOutpoint }.Concat(dd.Select(d => d.Outpoint)).Concat(fees.Select(f => f.Outpoint)).ToList();
        if (outpoints.Distinct().Count() != outpoints.Count)
            return Refuse(RefusalReasons.DuplicateInput, "The same coin is listed twice.");

        var collateral = CollateralScript.For(vault.UnlockHeight, principal, Convert.FromHexString(vault.OwnerKeyHex));
        var ownerTweaked = new TaprootInternalPubKey(Convert.FromHexString(vault.OwnerKeyHex)).GetTaprootFullPubKey().OutputKey.ToBytes();

        var tx = n.Network.CreateTransaction();
        tx.Version = DigiDollarScripts.MakeVersion(DigiDollarTxType.Redeem);
        tx.LockTime = new LockTime(vault.UnlockHeight);
        tx.Inputs.Add(new TxIn(vault.CollateralOutpoint) { Sequence = VaultSequence });
        foreach (var d in dd) tx.Inputs.Add(new TxIn(d.Outpoint) { Sequence = VaultSequence });
        foreach (var f in fees) tx.Inputs.Add(new TxIn(f.Outpoint) { Sequence = Sequence.Final });

        tx.Outputs.Add(new TxOut(Money.Satoshis(vault.CollateralSats), request.CollateralDestination.ScriptPubKey));
        if (ddChange > 0)
        {
            tx.Outputs.Add(new TxOut(Money.Zero, DigiDollarScripts.CreateOutputScript(ownerTweaked)));
            tx.Outputs.Add(new TxOut(Money.Zero, DataOutput(ddChange)));
        }

        var fee = DigiDollarFeeEstimator.Fee(tx);
        var feeIn = fees.Sum(f => f.ValueSats);
        var feeChange = feeIn - fee;
        if (feeChange < 0)
            return Refuse(RefusalReasons.InsufficientFeeInputs, $"The fee coins don't cover the {fee} sat fee.");
        long? dgbChange = null;
        if (feeChange >= DigiDollarConsensus.DustThreshold)
        {
            tx.Outputs.Add(new TxOut(Money.Satoshis(feeChange), request.ChangeAddress.ScriptPubKey));
            dgbChange = feeChange;
        }
        else
        {
            fee += feeChange;
        }

        var spent = new List<TxOut> { new(Money.Satoshis(vault.CollateralSats), collateral.ScriptPubKey) };
        spent.AddRange(dd.Select(d => d.ToTxOut()));
        spent.AddRange(fees.Select(f => f.ToTxOut()));

        CheckBuilt(tx, vault, dd.Count, fees.Count, feeIn);
        return new BuildResult.Built(tx, spent, fee, dgbChange, ddChange);
    }

    internal static Script DataOutput(long changeCents)
    {
        var s = new List<byte> { 0x6a };
        DigiDollarScripts.AppendDataPush(s, "DD"u8);
        DigiDollarScripts.AppendScriptNumPush(s, (long)DigiDollarTxType.Redeem);
        DigiDollarScripts.AppendScriptNumPush(s, changeCents);
        return new Script(s.ToArray());
    }

    /// <summary>The post-build checks in data-model.md. A failure is a bug in this builder, so it throws.</summary>
    private static void CheckBuilt(Transaction tx, VaultFacts vault, int ddCount, int feeCount, long feeIn)
    {
        if ((uint)tx.LockTime != (uint)vault.UnlockHeight)
            throw new InvalidOperationException("Redeem lock time is not the unlock height.");
        for (var i = 0; i < tx.Inputs.Count; i++)
        {
            var expected = i <= ddCount ? 0xFFFFFFFEu : 0xFFFFFFFFu;
            if ((uint)tx.Inputs[i].Sequence != expected)
                throw new InvalidOperationException($"Redeem input {i} has the wrong sequence.");
        }
        if (tx.Inputs.Count != 1 + ddCount + feeCount)
            throw new InvalidOperationException("Redeem inputs are not collateral, DD, fee.");
        var dgbOut = tx.Outputs.Where(o => o.Value > Money.Zero).Sum(o => o.Value.Satoshi);
        if (!tx.Outputs.Any(o => o.Value > Money.Zero))
            throw new InvalidOperationException("Redeem has no DGB output.");
        if (dgbOut > vault.CollateralSats + feeIn)
            throw new InvalidOperationException("Redeem DGB outputs exceed collateral plus fee inputs.");
    }

    private static BuildResult Refuse(string reason, string detail) => new BuildResult.Refused(reason, detail);
}
