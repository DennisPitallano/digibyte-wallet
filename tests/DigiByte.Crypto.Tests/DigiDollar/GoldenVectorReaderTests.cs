using System.Text.RegularExpressions;
using DigiByte.Crypto.DigiDollar;
using DigiByte.Crypto.DigiDollar.Models;
using NBitcoin;

namespace DigiByte.Crypto.Tests.DigiDollar;

/// <summary>
/// Spec 015 T016 (FR-006, FR-026): every golden vector reads back to its recorded facts, is well formed, and the file
/// holds no private key. The minimum-set checks wait on vectors from the mainnet home node and testnet26 (T017–T019).
/// </summary>
public partial class GoldenVectorReaderTests
{
    private const string WaitingForVectors =
        "Waiting for T017–T019: the mainnet home node's DigiDollar index and the testnet26 round trip (T038) supply the rest.";

    private static DigiDollarNetwork NetworkOf(GoldenVector v) => v.Network switch
    {
        "mainnet" => DigiDollarConsensus.Mainnet,
        "testnet" => DigiDollarConsensus.Testnet,
        "regtest" => DigiDollarConsensus.Regtest,
        _ => throw new InvalidOperationException($"{v.Id}: unknown network '{v.Network}'"),
    };

    private static Transaction Parse(GoldenVector v) => Transaction.Parse(v.Hex, NetworkOf(v).Network);

    [Theory, MemberData(nameof(GoldenVectors.AllData), MemberType = typeof(GoldenVectors))]
    public void EveryVector_IsWellFormed_AndItsHexHashesToItsTxid(GoldenVector v)
    {
        Assert.Contains(v.Source, GoldenVectors.Sources);
        Assert.Contains(v.Kind, GoldenVectors.Kinds);
        Assert.Matches("^[0-9a-f]{64}$", v.Block);
        Assert.Matches("^[0-9a-f]{64}$", v.Txid);
        Assert.True(v.Height > 0);
        Assert.Equal(v.Txid, Parse(v).GetHash().ToString());
        Assert.Equal(Parse(v).Inputs.Count, v.SpentOutputs.Count);
    }

    [Theory, MemberData(nameof(GoldenVectors.MintData), MemberType = typeof(GoldenVectors))]
    public void EveryMint_ReadsBackToItsFacts(GoldenVector v)
    {
        var f = Assert.IsType<ReadResult.Mint>(VaultReader.Read(Parse(v), NetworkOf(v))).Facts;
        Assert.Equal(v.Txid, f.MintTxid.ToString());
        Assert.Equal(v.Facts.CollateralVout, (int)f.CollateralOutpoint.N);
        Assert.Equal(v.Facts.CollateralSats, f.CollateralSats);
        Assert.Equal(v.Facts.PrincipalCents, f.PrincipalCents);
        Assert.Equal(v.Facts.Tier, f.Tier);
        Assert.Equal(v.Facts.UnlockHeight, f.UnlockHeight);
        Assert.Equal(v.Facts.OwnerKey, f.OwnerKeyHex);
        Assert.Equal(v.Facts.DdOutputVout, f.DdOutput.Vout);
        Assert.Equal(v.Facts.DdOutputKey, f.DdOutput.TweakedKeyHex);
        Assert.Equal(v.Facts.DdOutputCents, f.DdOutput.Cents);
        if (v.BuildHeight is { } build)
            Assert.Equal(f.UnlockHeight, DigiDollarConsensus.UnlockHeight(build, DigiDollarConsensus.TierByIndex(f.Tier)!));
    }

    /// <summary>A loop, not a theory: there are no redeem vectors until T018/T019, and an empty theory fails.</summary>
    [Fact]
    public void EveryRedeem_ReadsBackToItsFacts()
    {
        foreach (var v in GoldenVectors.All.Where(v => v.IsRedeem)) RedeemReadsBack(v);
    }

    private static void RedeemReadsBack(GoldenVector v)
    {
        var tx = Parse(v);
        var spent = tx.Inputs.Select((i, n) => (i.PrevOut, v.SpentOutputs[n].DdCents)).ToDictionary(p => p.PrevOut, p => p.DdCents);
        var f = Assert.IsType<ReadResult.Redeem>(VaultReader.Read(tx, NetworkOf(v), o => spent.GetValueOrDefault(o))).Facts;
        Assert.Equal(v.Txid, f.RedeemTxid.ToString());
        Assert.Equal(v.Facts.ClosedTxid, f.ClosedOutpoint.Hash.ToString());
        Assert.Equal(v.Facts.ClosedVout, (int)f.ClosedOutpoint.N);
        Assert.Equal(v.Facts.DdBurnedCents, f.DdBurnedCents);
        Assert.Equal(v.Facts.DdChangeCents, f.DdChangeCents);
        Assert.Equal(v.Facts.CollateralReturnSats, f.CollateralReturnSats);
        Assert.Equal(v.Facts.LockTime, f.LockTime);
    }

    [GeneratedRegex(@"\b[5KLc9][1-9A-HJ-NP-Za-km-z]{50,51}\b|\b[xtv]prv[1-9A-HJ-NP-Za-km-z]{100,}")]
    private static partial Regex PrivateKeyPattern();

    [Fact]
    public void TheFile_HoldsNoPrivateKey()
    {
        var text = File.ReadAllText(GoldenVectors.FilePath);
        Assert.DoesNotMatch(PrivateKeyPattern(), text);
        Assert.DoesNotContain("\"wif\"", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("privkey", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("seed", text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact(Skip = WaitingForVectors)]
    public void TheMinimumSet_IsPresent()
    {
        var mints = GoldenVectors.All.Where(v => v.IsMint).ToList();
        Assert.True(mints.Select(v => v.Facts.Tier).Distinct().Count() >= 2, "at least two mints of different tiers");
        Assert.Contains(GoldenVectors.All, v => v.Kind == "redeem-full");
        Assert.Contains(GoldenVectors.All, v => v.Kind is "redeem-change" or "redeem-err");
    }

    [Fact(Skip = WaitingForVectors)]
    public void TheFile_HoldsAtLeastSixVectors() => Assert.True(GoldenVectors.All.Count >= 6);
}
