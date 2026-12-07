using System.Text.Json;
using System.Text.Json.Serialization;

namespace DigiByte.Crypto.Tests.DigiDollar;

/// <summary>A spent output of a golden vector's transaction: what the signer and fee check need, plus DD cents for DD inputs.</summary>
public sealed record GoldenSpentOutput(long Value, string ScriptPubKey, long? DdCents);

/// <summary>
/// The facts a vector reads back to (data-model.md "GoldenVector"). Mint fields are set for mints; the
/// <c>closed*</c>, burn and change fields for redeems.
/// </summary>
public sealed record GoldenFacts(
    int? CollateralVout,
    long? CollateralSats,
    long? PrincipalCents,
    int? Tier,
    int? UnlockHeight,
    string? OwnerKey,
    int? DdOutputVout,
    string? DdOutputKey,
    long? DdOutputCents,
    string? ClosedTxid,
    int? ClosedVout,
    long? DdBurnedCents,
    long? DdChangeCents,
    long? CollateralReturnSats,
    uint? LockTime);

/// <summary>One recorded transaction from a real chain or Core's own regtest wallet (spec 015, FR-006).</summary>
public sealed record GoldenVector(
    string Id,
    string Network,
    string Kind,
    string Block,
    int Height,
    string Txid,
    string Hex,
    IReadOnlyList<GoldenSpentOutput> SpentOutputs,
    GoldenFacts Facts,
    bool? FeeRateIsDefault,
    long FeeSats,
    int? BuildHeight,
    string Source)
{
    public bool IsMint => Kind == "mint";

    public bool IsRedeem => Kind.StartsWith("redeem-", StringComparison.Ordinal);

    public override string ToString() => Id;
}

/// <summary>Loads <c>Vectors/golden-vectors.json</c> (copied to the test output) and exposes it as xUnit member data.</summary>
public static class GoldenVectors
{
    public static readonly string[] Kinds = ["mint", "redeem-full", "redeem-change", "redeem-err"];
    public static readonly string[] Sources = ["mainnet-chain", "testnet26-chain", "regtest-core-wallet"];

    private static readonly Lazy<IReadOnlyList<GoldenVector>> Loaded = new(Load);

    public static IReadOnlyList<GoldenVector> All => Loaded.Value;

    public static string FilePath => Path.Combine(AppContext.BaseDirectory, "DigiDollar", "Vectors", "golden-vectors.json");

    public static IEnumerable<object[]> AllData => All.Select(v => new object[] { v });

    public static IEnumerable<object[]> MintData => All.Where(v => v.IsMint).Select(v => new object[] { v });

    public static IEnumerable<object[]> RedeemData => All.Where(v => v.IsRedeem).Select(v => new object[] { v });

    private static IReadOnlyList<GoldenVector> Load()
    {
        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        };
        var json = File.ReadAllText(FilePath);
        return JsonSerializer.Deserialize<List<GoldenVector>>(json, options) ?? [];
    }
}
