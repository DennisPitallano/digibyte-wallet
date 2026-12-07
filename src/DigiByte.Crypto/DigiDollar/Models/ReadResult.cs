namespace DigiByte.Crypto.DigiDollar.Models;

/// <summary>
/// The reader's verdict on a transaction: <see cref="Mint"/>, <see cref="Redeem"/>, <see cref="Neither"/> or
/// <see cref="Invalid"/> with one of <see cref="InvalidReasons"/>. An invalid transaction never yields a vault.
/// </summary>
public abstract record ReadResult
{
    private ReadResult() { }

    public sealed record Mint(VaultFacts Facts) : ReadResult;

    public sealed record Redeem(RedeemFacts Facts) : ReadResult;

    public sealed record Neither : ReadResult
    {
        public static readonly Neither Instance = new();
    }

    public sealed record Invalid(string Reason) : ReadResult;
}

/// <summary>The reasons <see cref="ReadResult.Invalid"/> carries (data-model.md "ReadResult").</summary>
public static class InvalidReasons
{
    public const string Truncated = "truncated";
    public const string BadMarker = "bad_marker";
    public const string UnknownTier = "unknown_tier";
    public const string ScriptPayloadMismatch = "script_payload_mismatch";
    public const string DuplicateDataOutput = "duplicate_data_output";
    public const string TrailingBytes = "trailing_bytes";
    public const string DdOutputMismatch = "dd_output_mismatch";
    public const string LegacyRedeemData = "legacy_redeem_data";
}
