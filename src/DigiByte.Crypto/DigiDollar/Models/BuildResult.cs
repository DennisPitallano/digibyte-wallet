using NBitcoin;

namespace DigiByte.Crypto.DigiDollar.Models;

/// <summary>
/// What a mint or redeem builder returns: <see cref="Built"/> with the unsigned transaction, or <see cref="Refused"/> with a
/// reason from data-model.md. A refusal never carries a transaction (FR-009).
/// </summary>
public abstract record BuildResult
{
    private BuildResult() { }

    public sealed record Built(
        Transaction Unsigned,
        IReadOnlyList<TxOut> SpentOutputs,
        long FeeSats,
        long? DgbChangeSats,
        long? DdChangeCents) : BuildResult;

    public sealed record Refused(string Reason, string Detail) : BuildResult;
}
