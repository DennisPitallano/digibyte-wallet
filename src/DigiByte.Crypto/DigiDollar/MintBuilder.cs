using DigiByte.Crypto.DigiDollar.Models;
using DigiByte.Crypto.Transactions;
using NBitcoin;

namespace DigiByte.Crypto.DigiDollar;

/// <summary>
/// Builds an unsigned DigiDollar mint exactly as DigiByte Core's <c>MintTxBuilder::BuildMintTransaction</c> shapes it
/// (spec 015 US2, research R1; <c>src/digidollar/txbuilder.cpp:418–568</c> @ v9.26.7):
/// <list type="number">
/// <item>Version <c>0x0770 | (1 &lt;&lt; 24)</c>; inputs are the funding coins in the caller's order.</item>
/// <item>Outputs: collateral P2TR, the zero-value DigiDollar P2TR to the owner key tweaked, the data output
/// <c>OP_RETURN "DD" 1 &lt;cents&gt; &lt;unlock&gt; &lt;tier&gt; &lt;owner32&gt;</c>, then DGB change of at least 1,000 sats.</item>
/// <item>Two-pass fee at the Qt wallet's mint rate (<see cref="DigiDollarFeeEstimator.MintFee"/>): without change, then with
/// change; change that becomes dust goes to the fee.</item>
/// </list>
/// Every validation runs first, and a refusal carries no transaction (FR-009). Pure (FR-012). Nothing is signed or sent.
/// </summary>
public static class MintBuilder
{
    public static BuildResult Build(MintRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Network);
        var n = request.Network;

        if (request.PrincipalCents < n.MinMintCents || request.PrincipalCents > n.MaxMintCents)
            return Refuse(RefusalReasons.AmountOutOfRange, $"A mint must be between {n.MinMintCents} and {n.MaxMintCents} cents.");
        if (request.PrincipalCents < n.MinOutputCents)
            return Refuse(RefusalReasons.DdOutputBelowMinimum, $"A DigiDollar output must be at least {n.MinOutputCents} cents.");
        var tier = DigiDollarConsensus.TierByIndex(request.Tier);
        if (tier is null)
            return Refuse(RefusalReasons.UnknownTier, $"Tier {request.Tier} is not a lock tier.");
        if (request.BuildHeight <= 0)
            return Refuse(RefusalReasons.InvalidBuildHeight, "The build height must be positive.");
        if (request.OwnerKey is null || !CollateralScript.IsValidXOnly(request.OwnerKey))
            return Refuse(RefusalReasons.InvalidOwnerKey, "The owner key is not a valid 32-byte x-only key.");

        var quote = request.Quote;
        if (quote is null || quote.Tier != request.Tier || quote.PrincipalCents != request.PrincipalCents)
            return Refuse(RefusalReasons.QuoteMismatch, "The quote is for a different amount or tier.");
        if (request.BuildHeight > quote.UsableUntilHeight || request.BuildHeight < quote.Height)
            return Refuse(RefusalReasons.QuoteStale, $"The quote from height {quote.Height} can't be used at height {request.BuildHeight}.");
        if (request.CollateralSats < quote.MinimumSats || request.CollateralSats < DigiDollarConsensus.CollateralDust)
            return Refuse(RefusalReasons.CollateralBelowRequirement, "The collateral is below the node's requirement.");

        if (request.ChangeAddress is null)
            return Refuse(RefusalReasons.NoChangeAddress, "A DGB change address is required.");
        if (request.ChangeAddress.Network != n.Network)
            return Refuse(RefusalReasons.WrongNetwork, "The change address is for another network.");
        if (request.ChangeAddress.ScriptPubKey.IsScriptType(ScriptType.Taproot))
            // Core's mint resolves change with allowTaproot=false.
            return Refuse(RefusalReasons.NoChangeAddress, "Core doesn't accept a Taproot change address for a mint.");

        var coins = request.FundingCoins;
        if (coins is not { Count: > 0 })
            return Refuse(RefusalReasons.InsufficientFunds, "No funding coins were given.");
        if (coins.Any(c => !SingleKey.IsSupported(c.ScriptPubKey)))
            return Refuse(RefusalReasons.MultisigNotSupported, "Only single-key P2WPKH and P2TR coins can fund a mint.");
        if (coins.Select(c => c.Outpoint).Distinct().Count() != coins.Count)
            return Refuse(RefusalReasons.DuplicateInput, "The same coin is listed twice.");
        var totalIn = coins.Sum(c => c.ValueSats);
        if (totalIn < request.CollateralSats + DigiDollarConsensus.MinDdTxFee)
            return Refuse(RefusalReasons.InsufficientFunds, "The coins don't cover the collateral and the 0.1 DGB fee.");

        var unlock = DigiDollarConsensus.UnlockHeight(request.BuildHeight, tier);
        var collateral = CollateralScript.For(unlock, request.PrincipalCents, request.OwnerKey);
        var ownerTweaked = new TaprootInternalPubKey(request.OwnerKey).GetTaprootFullPubKey().OutputKey.ToBytes();

        var tx = n.Network.CreateTransaction();
        tx.Version = DigiDollarScripts.MakeVersion(DigiDollarTxType.Mint);
        foreach (var c in coins) tx.Inputs.Add(new TxIn(c.Outpoint) { Sequence = Sequence.Final });
        tx.Outputs.Add(new TxOut(Money.Satoshis(request.CollateralSats), collateral.ScriptPubKey));
        tx.Outputs.Add(new TxOut(Money.Zero, DigiDollarScripts.CreateOutputScript(ownerTweaked)));
        tx.Outputs.Add(new TxOut(Money.Zero, DataOutput(request.PrincipalCents, unlock, request.Tier, request.OwnerKey)));

        // Core's two passes (txbuilder.cpp:510–563).
        var feeWithoutChange = DigiDollarFeeEstimator.MintFee(tx);
        var change = totalIn - request.CollateralSats - feeWithoutChange;
        if (change < 0)
            return Refuse(RefusalReasons.InsufficientFunds, "The coins don't cover the collateral and the fee.");

        long fee;
        long? dgbChange = null;
        if (change >= DigiDollarConsensus.DustThreshold)
        {
            tx.Outputs.Add(new TxOut(Money.Satoshis(change), request.ChangeAddress.ScriptPubKey));
            fee = DigiDollarFeeEstimator.MintFee(tx);
            if (fee > totalIn * DigiDollarConsensus.MaxFeeRatio)
                return Refuse(RefusalReasons.FeeTooHigh, "The fee would be more than half of the inputs.");
            change = totalIn - request.CollateralSats - fee;
            if (change < 0)
                return Refuse(RefusalReasons.InsufficientFunds, "The coins don't cover the collateral and the fee.");
            if (change < DigiDollarConsensus.DustThreshold)
            {
                tx.Outputs.RemoveAt(tx.Outputs.Count - 1);
                fee += change;
            }
            else
            {
                tx.Outputs[^1].Value = Money.Satoshis(change);
                dgbChange = change;
            }
        }
        else
        {
            fee = feeWithoutChange + change;
        }

        // Stricter than Core, which only checks the ratio when it adds change: never pay more than half the inputs in fees.
        if (fee > totalIn * DigiDollarConsensus.MaxFeeRatio)
            return Refuse(RefusalReasons.FeeTooHigh, "The fee would be more than half of the inputs.");

        var spent = coins.Select(c => c.ToTxOut()).ToList();
        return new BuildResult.Built(tx, spent, fee, dgbChange, null);
    }

    /// <summary>Core's mint data output; every number is a <c>CScriptNum</c> data push.</summary>
    internal static Script DataOutput(long cents, long unlock, int tier, ReadOnlySpan<byte> owner)
    {
        var s = new List<byte> { 0x6a };
        DigiDollarScripts.AppendDataPush(s, "DD"u8);
        DigiDollarScripts.AppendScriptNumPush(s, (long)DigiDollarTxType.Mint);
        DigiDollarScripts.AppendScriptNumPush(s, cents);
        DigiDollarScripts.AppendScriptNumPush(s, unlock);
        DigiDollarScripts.AppendScriptNumPush(s, tier);
        DigiDollarScripts.AppendDataPush(s, owner);
        return new Script(s.ToArray());
    }

    private static BuildResult Refuse(string reason, string detail) => new BuildResult.Refused(reason, detail);
}

/// <summary>Which funding scripts this spec can sign: single-key P2WPKH and P2TR (FR-007a).</summary>
internal static class SingleKey
{
    public static bool IsSupported(Script script) =>
        script.IsScriptType(ScriptType.P2WPKH) || script.IsScriptType(ScriptType.Taproot);
}
