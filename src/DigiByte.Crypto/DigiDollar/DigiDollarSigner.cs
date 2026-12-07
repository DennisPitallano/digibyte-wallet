using NBitcoin;

namespace DigiByte.Crypto.DigiDollar;

/// <summary>
/// Signs mints and redeems built by <see cref="MintBuilder"/> and <see cref="RedeemBuilder"/> (spec 015, research R7).
/// <list type="bullet">
/// <item>P2WPKH inputs: BIP143 <c>SIGHASH_ALL</c>, witness <c>[sig, pubkey]</c>.</item>
/// <item>P2TR inputs (DigiDollar and Taproot fee coins): BIP86 key-path spend with the tweaked key, <c>SIGHASH_DEFAULT</c>.</item>
/// <item>The collateral (redeem input 0): BIP341 script path through the Normal leaf, signed with the UNTWEAKED owner key;
/// witness <c>[sig64, NormalLeaf, NormalControlBlock]</c>. The ERR leaf is never used.</item>
/// </list>
/// The keys stay in memory; nothing is logged or stored. Returns a signed copy; the input is not changed.
/// </summary>
public static class DigiDollarSigner
{
    public static Transaction SignMint(Transaction unsigned, IReadOnlyList<TxOut> spent, IReadOnlyList<Key> fundingKeys)
    {
        ArgumentNullException.ThrowIfNull(unsigned);
        ArgumentNullException.ThrowIfNull(fundingKeys);
        CheckSpent(unsigned, spent);
        if (fundingKeys.Count != unsigned.Inputs.Count)
            throw new ArgumentException("One funding key is needed per input.", nameof(fundingKeys));

        var tx = unsigned.Clone();
        var pre = tx.PrecomputeTransactionData(spent.ToArray());
        for (var i = 0; i < tx.Inputs.Count; i++)
            SignSingleKey(tx, pre, spent, i, fundingKeys[i]);
        return tx;
    }

    public static Transaction SignRedeem(Transaction unsigned, IReadOnlyList<TxOut> spent, CollateralScript collateral,
        Key ownerUntweaked, IReadOnlyList<Key> ddKeys, IReadOnlyList<Key> feeKeys)
    {
        ArgumentNullException.ThrowIfNull(unsigned);
        ArgumentNullException.ThrowIfNull(collateral);
        ArgumentNullException.ThrowIfNull(ownerUntweaked);
        ArgumentNullException.ThrowIfNull(ddKeys);
        ArgumentNullException.ThrowIfNull(feeKeys);
        CheckSpent(unsigned, spent);

        if (!ownerUntweaked.PubKey.TaprootInternalKey.ToBytes().AsSpan().SequenceEqual(collateral.OwnerKey))
            throw new ArgumentException("The owner key doesn't match the vault's collateral.", nameof(ownerUntweaked));
        if (spent[0].ScriptPubKey != collateral.ScriptPubKey)
            throw new ArgumentException("Input 0 doesn't spend this collateral.", nameof(spent));
        if (1 + ddKeys.Count + feeKeys.Count != unsigned.Inputs.Count)
            throw new ArgumentException("One key is needed per DigiDollar and fee input.");

        var tx = unsigned.Clone();
        var pre = tx.PrecomputeTransactionData(spent.ToArray());

        var exec = new TaprootExecutionData(0, collateral.NormalLeaf.LeafHash) { SigHash = TaprootSigHash.Default };
        var hash = tx.GetSignatureHashTaproot(pre, exec);
        var sig = ownerUntweaked.SignTaprootScriptSpend(hash, TaprootSigHash.Default);
        tx.Inputs[0].WitScript = new WitScript(Op.GetPushOp(sig.ToBytes()), Op.GetPushOp(collateral.NormalLeaf.Script.ToBytes()), Op.GetPushOp(collateral.NormalControlBlock));

        var keys = ddKeys.Concat(feeKeys).ToList();
        for (var i = 1; i < tx.Inputs.Count; i++)
            SignSingleKey(tx, pre, spent, i, keys[i - 1]);
        return tx;
    }

    private static void SignSingleKey(Transaction tx, PrecomputedTransactionData pre, IReadOnlyList<TxOut> spent, int i, Key key)
    {
        ArgumentNullException.ThrowIfNull(key);
        var script = spent[i].ScriptPubKey;
        if (script.IsScriptType(ScriptType.P2WPKH))
        {
            if (key.PubKey.WitHash.ScriptPubKey != script)
                throw new ArgumentException($"The key for input {i} doesn't match its P2WPKH script.");
            var hash = tx.GetSignatureHash(key.PubKey.WitHash.AsKeyId().ScriptPubKey, i, SigHash.All, spent[i], HashVersion.WitnessV0, pre);
            var sig = key.Sign(hash, new SigningOptions(SigHash.All, useLowR: true));
            tx.Inputs[i].WitScript = new WitScript(Op.GetPushOp(sig.ToBytes()), Op.GetPushOp(key.PubKey.ToBytes()));
        }
        else if (script.IsScriptType(ScriptType.Taproot))
        {
            var outputKey = key.PubKey.TaprootInternalKey.GetTaprootFullPubKey().OutputKey;
            if (outputKey.ScriptPubKey != script)
                throw new ArgumentException($"The key for input {i} doesn't match its Taproot script.");
            var hash = tx.GetSignatureHashTaproot(pre, new TaprootExecutionData(i) { SigHash = TaprootSigHash.Default });
            var sig = key.CreateTaprootKeyPair().SignTaprootKeySpend(hash, TaprootSigHash.Default);
            tx.Inputs[i].WitScript = new WitScript(Op.GetPushOp(sig.ToBytes()));
        }
        else
        {
            throw new ArgumentException($"Input {i} isn't a single-key P2WPKH or P2TR output.");
        }
    }

    private static void CheckSpent(Transaction tx, IReadOnlyList<TxOut>? spent)
    {
        if (spent is null || spent.Count != tx.Inputs.Count || spent.Any(s => s is null))
            throw new ArgumentException("Every input's spent output is needed to sign.", nameof(spent));
    }
}
