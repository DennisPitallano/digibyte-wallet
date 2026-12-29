using DigiByte.Crypto.Networks;
using NBitcoin;

namespace DigiByte.Crypto.Transactions;

/// <summary>
/// Builds and signs DigiByte transactions.
/// </summary>
public class DigiByteTransactionBuilder
{
    private readonly Network _network;

    public DigiByteTransactionBuilder(Network? network = null)
    {
        _network = network ?? DigiByteNetwork.Mainnet;
    }

    /// <summary>
    /// Builds a simple send transaction with an optional OP_RETURN memo.
    /// </summary>
    public Transaction BuildSendTransaction(
        IEnumerable<Utxo> utxos,
        BitcoinAddress destination,
        Money amount,
        BitcoinAddress changeAddress,
        FeeRate feeRate,
        string? memo = null) =>
        BuildMultiOutputTransaction(utxos, [(destination, amount)], changeAddress, feeRate, memo);

    /// <summary>
    /// Builds a transaction with one or more outputs and an optional OP_RETURN memo. Every recipient gets exactly the amount given.
    /// Change too small to be an output of its own is left to the fee, and when the coins cover the amounts and the fee but not a
    /// change output as well (sending everything), there is none. Throws <see cref="NotEnoughFundsException"/> when they don't.
    /// </summary>
    public Transaction BuildMultiOutputTransaction(
        IEnumerable<Utxo> utxos,
        IEnumerable<(BitcoinAddress Address, Money Amount)> outputs,
        BitcoinAddress changeAddress,
        FeeRate feeRate,
        string? memo = null)
    {
        var coins = utxos.ToList();
        var recipients = outputs.ToList();
        var paid = recipients.Aggregate(Money.Zero, (sum, o) => sum + o.Amount);

        Transaction tx;
        try
        {
            tx = Build(coins, recipients, changeAddress, memo, b => b.SendEstimatedFees(feeRate));
        }
        catch (NotEnoughFundsException)
        {
            var left = coins.Aggregate(Money.Zero, (sum, c) => sum + c.Amount) - paid;
            if (left < TransactionSize.FeeWithoutChange(coins, recipients.Select(r => r.Address.ScriptPubKey), memo, feeRate))
                throw;
            return Build(coins, recipients, changeAddress, memo, b => b.SendFees(left));
        }

        var used = tx.Inputs.Select(i => i.PrevOut).ToHashSet();
        var spent = coins.Where(c => used.Contains(new OutPoint(c.TransactionId, c.OutputIndex))).ToList();
        var fee = spent.Aggregate(Money.Zero, (sum, c) => sum + c.Amount) - tx.TotalOut;
        var change = tx.TotalOut - paid;
        return change > Money.Zero && change.Satoshi < TransactionSize.SmallestChangeSatoshis
            ? Build(spent, recipients, changeAddress, memo, b => b.SendFees(fee + change))
            : tx;
    }

    private Transaction Build(
        List<Utxo> coins, List<(BitcoinAddress Address, Money Amount)> outputs, BitcoinAddress changeAddress, string? memo,
        Action<TransactionBuilder> setFee)
    {
        var builder = _network.CreateTransactionBuilder();
        // Disable NBitcoin's dust prevention — it uses Bitcoin's dust relay fee
        // which incorrectly rejects OP_RETURN outputs and doesn't match DigiByte's policy.
        builder.DustPrevention = false;

        foreach (var utxo in coins)
        {
            builder.AddCoins(utxo.ToCoin());
            builder.AddKeys(utxo.PrivateKey);
        }

        foreach (var (address, amount) in outputs)
        {
            builder.Send(address, amount);
        }

        // Embed memo as an OP_RETURN output (max 80 bytes, unspendable)
        if (TransactionSize.MemoScript(memo) is { } memoScript)
            builder.Send(memoScript, Money.Zero);

        builder.SetChange(changeAddress);
        setFee(builder);

        return builder.BuildTransaction(sign: true);
    }

    /// <summary>
    /// Builds a "send all" transaction — spends all UTXOs to a single destination, minus the fee.
    /// No change output. Used for sweeps (e.g., BIP44→BIP84 migration).
    /// </summary>
    public Transaction BuildSendAllTransaction(
        IEnumerable<Utxo> utxos,
        BitcoinAddress destination,
        FeeRate feeRate)
    {
        var utxoList = utxos.ToList();
        var builder = _network.CreateTransactionBuilder();
        builder.DustPrevention = false;

        foreach (var utxo in utxoList)
        {
            builder.AddCoins(utxo.ToCoin());
            builder.AddKeys(utxo.PrivateKey);
        }

        // SendAllRemaining sends total minus fee to the destination
        builder.SendAllRemaining(destination);
        builder.SendEstimatedFees(feeRate);

        return builder.BuildTransaction(sign: true);
    }

    /// <summary>
    /// Estimates the fee for a transaction without signing.
    /// </summary>
    public Money EstimateFee(
        int inputCount,
        int outputCount,
        FeeRate feeRate,
        ScriptPubKeyType inputType = ScriptPubKeyType.Segwit)
    {
        // Approximate vbytes for SegWit: ~68 per input, ~31 per output, ~10 overhead
        int estimatedVBytes = inputType switch
        {
            ScriptPubKeyType.Segwit => 10 + (inputCount * 68) + (outputCount * 31),
            ScriptPubKeyType.Legacy => 10 + (inputCount * 148) + (outputCount * 34),
            _ => 10 + (inputCount * 68) + (outputCount * 31)
        };

        return feeRate.GetFee(estimatedVBytes);
    }

    /// <summary>
    /// Verifies a transaction is properly signed and valid.
    /// </summary>
    public bool Verify(Transaction transaction, IEnumerable<ICoin> spentCoins)
    {
        var builder = _network.CreateTransactionBuilder();
        builder.AddCoins(spentCoins);
        return builder.Verify(transaction);
    }
}

/// <summary>
/// Represents an unspent transaction output with its private key for signing.
/// </summary>
public class Utxo
{
    public required uint256 TransactionId { get; init; }
    public required uint OutputIndex { get; init; }
    public required Money Amount { get; init; }
    public required Script ScriptPubKey { get; init; }
    public required Key PrivateKey { get; init; }
    public int Confirmations { get; init; }

    public Coin ToCoin()
    {
        return new Coin(
            new OutPoint(TransactionId, OutputIndex),
            new TxOut(Amount, ScriptPubKey));
    }
}
