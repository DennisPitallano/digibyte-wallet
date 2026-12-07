using NBitcoin;

namespace DigiByte.Crypto.DigiDollar.Models;

/// <summary>A DGB coin to spend: outpoint, value in sats and the script it pays.</summary>
public sealed record CoinInput(OutPoint Outpoint, long ValueSats, Script ScriptPubKey)
{
    public TxOut ToTxOut() => new(Money.Satoshis(ValueSats), ScriptPubKey);
}

/// <summary>A DigiDollar output to spend: a <see cref="CoinInput"/> (value normally 0) plus its DigiDollar amount in cents.</summary>
public sealed record DdCoinInput(OutPoint Outpoint, long ValueSats, Script ScriptPubKey, long AmountCents)
{
    public TxOut ToTxOut() => new(Money.Satoshis(ValueSats), ScriptPubKey);
}
