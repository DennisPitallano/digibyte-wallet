using DigiByte.Crypto.DigiDollar.Models;
using DigiByte.Crypto.Transactions;
using NBitcoin;

namespace DigiByte.Crypto.DigiDollar;

/// <summary>
/// Classifies a transaction as a DigiDollar mint, a redeem, neither or invalid, and returns the vault or closing facts
/// (spec 015 US3; FR-011, FR-014, FR-015). Pure: no I/O, no clock (FR-012).
///
/// The type comes from <c>nVersion</c> (low 16 bits 0x0770, type in the top byte). For a mint, the collateral script is
/// rebuilt from the data output's facts with <see cref="CollateralScript.For"/> and must appear exactly once, so the
/// collateral is found by script, not by position; there must be exactly one zero-value DigiDollar output, paying the
/// owner key tweaked. For a redeem, the closed vault is input 0.
/// </summary>
public static class VaultReader
{
    public static ReadResult Read(Transaction tx, DigiDollarNetwork network) => Read(tx, network, null);

    /// <summary>
    /// Reads <paramref name="tx"/>. For a redeem, <paramref name="ddInputCents"/> gives the DigiDollar amount of each input
    /// it knows (null for a non-DD input); without it the burned amount is left null.
    /// </summary>
    public static ReadResult Read(Transaction tx, DigiDollarNetwork network, Func<OutPoint, long?>? ddInputCents)
    {
        ArgumentNullException.ThrowIfNull(tx);
        ArgumentNullException.ThrowIfNull(network);
        // Refuse parameters that aren't one of the three DigiByte networks' own (FR-014).
        if (!ReferenceEquals(DigiDollarConsensus.For(network.Network), network))
            throw new ArgumentException("These DigiDollar parameters don't belong to a DigiByte network.", nameof(network));

        if (!DigiDollarScripts.IsDigiDollarVersion(tx.Version)) return ReadResult.Neither.Instance;
        return DigiDollarScripts.GetTxType(tx.Version) switch
        {
            DigiDollarTxType.Mint => ReadMint(tx, network),
            DigiDollarTxType.Redeem => ReadRedeem(tx, ddInputCents),
            _ => ReadResult.Neither.Instance,
        };
    }

    private static ReadResult ReadMint(Transaction tx, DigiDollarNetwork network)
    {
        var dataOutputs = tx.Outputs.Where(o => DigiDollarScripts.IsDdDataOutput(o.ScriptPubKey)).ToList();
        if (dataOutputs.Count > 1) return new ReadResult.Invalid(InvalidReasons.DuplicateDataOutput);
        if (dataOutputs.Count == 0)
        {
            var anyOpReturn = tx.Outputs.Any(o => o.ScriptPubKey.ToBytes() is [0x6a, ..]);
            return new ReadResult.Invalid(anyOpReturn ? InvalidReasons.BadMarker : InvalidReasons.Truncated);
        }

        var error = DigiDollarScripts.TryParseMintPayload(dataOutputs[0].ScriptPubKey, out var payload);
        if (error is not null) return new ReadResult.Invalid(error);
        var p = payload!;

        if (DigiDollarConsensus.TierByIndex(p.Tier) is null) return new ReadResult.Invalid(InvalidReasons.UnknownTier);
        if (!CollateralScript.IsValidXOnly(p.OwnerKey)) return new ReadResult.Invalid(InvalidReasons.ScriptPayloadMismatch);

        var collateral = CollateralScript.For(p.UnlockHeight, p.Cents, p.OwnerKey);
        var collateralIdx = Indexes(tx, o => o.ScriptPubKey == collateral.ScriptPubKey);
        if (collateralIdx.Count != 1) return new ReadResult.Invalid(InvalidReasons.ScriptPayloadMismatch);

        var ownerTweaked = new TaprootInternalPubKey(p.OwnerKey).GetTaprootFullPubKey().OutputKey.ToBytes();
        var expectedDd = DigiDollarScripts.CreateOutputScript(ownerTweaked);
        // Every zero-value P2TR output other than the collateral is a DigiDollar output; a mint has exactly one, paying the
        // owner key tweaked. A non-zero output to that key isn't a DigiDollar output either.
        var ddIdx = Indexes(tx, o => o.Value == Money.Zero && DigiDollarScripts.TryGetOutputKey(o.ScriptPubKey, out _)
                                     && o.ScriptPubKey != collateral.ScriptPubKey);
        if (ddIdx.Count != 1 || tx.Outputs[ddIdx[0]].ScriptPubKey != expectedDd)
            return new ReadResult.Invalid(InvalidReasons.DdOutputMismatch);

        var txid = tx.GetHash();
        var facts = new VaultFacts(
            txid,
            new OutPoint(txid, (uint)collateralIdx[0]),
            tx.Outputs[collateralIdx[0]].Value.Satoshi,
            p.Cents,
            p.Tier,
            p.UnlockHeight,
            Convert.ToHexStringLower(p.OwnerKey),
            new DdOutputRef(ddIdx[0], Convert.ToHexStringLower(ownerTweaked), p.Cents),
            network);
        return new ReadResult.Mint(facts);
    }

    private static ReadResult ReadRedeem(Transaction tx, Func<OutPoint, long?>? ddInputCents)
    {
        if (tx.Inputs.Count == 0 || tx.Outputs.Count == 0) return new ReadResult.Invalid(InvalidReasons.Truncated);
        if (tx.Outputs.Any(o => DigiDollarScripts.IsLegacyDdDataOutput(o.ScriptPubKey)))
            return new ReadResult.Invalid(InvalidReasons.LegacyRedeemData);

        var dataOutputs = tx.Outputs.Where(o => DigiDollarScripts.IsDdDataOutput(o.ScriptPubKey)).ToList();
        if (dataOutputs.Count > 1) return new ReadResult.Invalid(InvalidReasons.DuplicateDataOutput);

        long change = 0;
        if (dataOutputs.Count == 1)
        {
            var error = DigiDollarScripts.TryParseRedeemPayload(dataOutputs[0].ScriptPubKey, out change);
            if (error is not null) return new ReadResult.Invalid(error);
        }

        // DD change outputs are the zero-value P2TR outputs; there must be one exactly when there is change.
        var ddOutputs = tx.Outputs.Count(o => o.Value == Money.Zero && DigiDollarScripts.TryGetOutputKey(o.ScriptPubKey, out _));
        if ((change > 0) != (ddOutputs > 0) || ddOutputs > 1) return new ReadResult.Invalid(InvalidReasons.DdOutputMismatch);

        long? burned = null;
        if (ddInputCents is not null)
        {
            long sum = 0;
            for (var i = 1; i < tx.Inputs.Count; i++)
                sum += ddInputCents(tx.Inputs[i].PrevOut) ?? 0;
            burned = sum - change;
        }

        var facts = new RedeemFacts(
            tx.GetHash(),
            tx.Inputs[0].PrevOut,
            burned,
            change,
            tx.Outputs[0].Value.Satoshi,
            (uint)tx.LockTime);
        return new ReadResult.Redeem(facts);
    }

    private static List<int> Indexes(Transaction tx, Func<TxOut, bool> match)
    {
        var result = new List<int>();
        for (var i = 0; i < tx.Outputs.Count; i++)
            if (match(tx.Outputs[i])) result.Add(i);
        return result;
    }
}
