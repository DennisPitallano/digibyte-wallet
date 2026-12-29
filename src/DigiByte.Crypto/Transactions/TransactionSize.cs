using NBitcoin;

namespace DigiByte.Crypto.Transactions;

/// <summary>
/// The size a signed transaction will have, worked out from its inputs and outputs before it is built. Signatures count at their
/// largest, so a fee made from this size never falls below the rate it was made for.
/// </summary>
public static class TransactionSize
{
    /// <summary>DigiByte's minimum relay fee: 100,000 sat/kB.</summary>
    public const int MinFeeRateSatPerVByte = 100;

    /// <summary>
    /// Change below this (0.0001 DGB) is left to the fee instead of being made into an output: nodes refuse tiny outputs as dust,
    /// and spending one would cost more than it holds.
    /// </summary>
    public const long SmallestChangeSatoshis = 10_000;

    private const int MaxMemoBytes = 80;
    private const int SignatureBytes = 72;      // DER with its hash type, at its largest
    private const int CompressedKeyBytes = 33;
    private const int P2wpkhScriptBytes = 22;

    /// <summary>The script an OP_RETURN memo becomes (cut at 80 bytes), or null when there is no memo.</summary>
    public static Script? MemoScript(string? memo)
    {
        if (string.IsNullOrWhiteSpace(memo)) return null;
        var bytes = System.Text.Encoding.UTF8.GetBytes(memo);
        if (bytes.Length > MaxMemoBytes) bytes = bytes[..MaxMemoBytes];
        return TxNullDataTemplate.Instance.GenerateScriptPubKey(bytes);
    }

    /// <summary>Virtual size of a transaction spending these coins to outputs with scripts of these lengths.</summary>
    /// <param name="witnessInputs">Inputs that spend native SegWit (P2WPKH) coins.</param>
    /// <param name="legacyKeyBytes">One entry per P2PKH input: the length of the public key it reveals.</param>
    /// <param name="outputScriptBytes">The script length of every output.</param>
    public static int VirtualSize(int witnessInputs, IReadOnlyCollection<int> legacyKeyBytes, IReadOnlyCollection<int> outputScriptBytes)
    {
        var inputs = witnessInputs + legacyKeyBytes.Count;
        long weight = 4L * (8 + VarInt(inputs) + VarInt(outputScriptBytes.Count));
        if (witnessInputs > 0) weight += 2 + legacyKeyBytes.Count;  // marker and flag, and an empty witness per legacy input
        weight += witnessInputs * (4L * 41 + 3 + SignatureBytes + CompressedKeyBytes);
        foreach (var key in legacyKeyBytes)
            weight += 4L * (36 + 4 + 1 + 1 + SignatureBytes + 1 + key);
        foreach (var script in outputScriptBytes)
            weight += 4L * (8 + VarInt(script) + script);
        return (int)((weight + 3) / 4);
    }

    /// <summary>The fee for sending these coins to these outputs (and a memo) with no change output.</summary>
    public static Money FeeWithoutChange(IReadOnlyCollection<Utxo> coins, IEnumerable<Script> outputs, string? memo, FeeRate feeRate)
    {
        var scripts = outputs.Select(s => s.Length).ToList();
        if (MemoScript(memo) is { } memoScript) scripts.Add(memoScript.Length);
        return feeRate.GetFee(VirtualSize(
            coins.Count(c => IsWitness(c.ScriptPubKey)),
            coins.Where(c => !IsWitness(c.ScriptPubKey)).Select(c => c.PrivateKey.PubKey.ToBytes().Length).ToList(),
            scripts));
    }

    public static bool IsWitness(Script scriptPubKey) => PayToWitPubKeyHashTemplate.Instance.CheckScriptPubKey(scriptPubKey);

    /// <summary>The length of the change output's script: the wallet's change is always native SegWit.</summary>
    public static int ChangeScriptBytes => P2wpkhScriptBytes;

    private static int VarInt(int value) => value < 253 ? 1 : 3;
}
