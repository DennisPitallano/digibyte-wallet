using DigiByte.Crypto.DigiDollar;
using DigiByte.Crypto.DigiDollar.Models;
using DigiByte.Crypto.Networks;
using DigiByte.Crypto.Transactions;
using NBitcoin;
using static DigiByte.Crypto.Tests.DigiDollar.BuilderTestKit;

namespace DigiByte.Crypto.Tests.DigiDollar;

/// <summary>Spec 015 T024: the mint builder against the golden vectors, and every refusal (SC-002, SC-003).</summary>
public class MintBuilderTests
{
    private static string Refusal(BuildResult r) => Assert.IsType<BuildResult.Refused>(r).Reason;

    private static Network NetworkOf(GoldenVector v) => DigiByteNetworkSet.Instance.GetNetwork(
        v.Network == "mainnet" ? ChainName.Mainnet : v.Network == "testnet" ? ChainName.Testnet : ChainName.Regtest);

    [Fact]
    public void GoldenMints_AreRebuiltOutputForOutput()
    {
        var mints = GoldenVectors.All.Where(v => v.IsMint).ToList();
        Assert.NotEmpty(mints);
        foreach (var v in mints)
        {
            var net = NetworkOf(v);
            var real = Transaction.Parse(v.Hex, net);
            var f = v.Facts;
            var change = real.Outputs.Skip(3).Single();
            var coins = real.Inputs.Select((input, i) => new CoinInput(input.PrevOut, v.SpentOutputs[i].Value,
                new Script(Convert.FromHexString(v.SpentOutputs[i].ScriptPubKey)))).ToList();
            var quote = new CollateralQuote(f.PrincipalCents!.Value, f.Tier!.Value, 1, 200, 10_000, 1, f.CollateralSats!.Value,
                f.CollateralSats.Value, v.BuildHeight!.Value);

            var req = new MintRequest(f.PrincipalCents.Value, f.Tier.Value, v.BuildHeight.Value, Convert.FromHexString(f.OwnerKey!),
                quote, f.CollateralSats.Value, coins, change.ScriptPubKey.GetDestinationAddress(net), DigiDollarConsensus.For(net));
            var result = MintBuilder.Build(req);
            var built = result as BuildResult.Built ?? throw new Xunit.Sdk.XunitException($"{v.Id}: refused, {result}");

            Assert.Equal(real.Version, built.Unsigned.Version);
            Assert.Equal(real.LockTime, built.Unsigned.LockTime);
            Assert.Equal(real.Inputs.Select(i => (i.PrevOut, i.Sequence)), built.Unsigned.Inputs.Select(i => (i.PrevOut, i.Sequence)));
            Assert.Equal(real.Outputs.Count, built.Unsigned.Outputs.Count);
            for (var i = 0; i < 3; i++)
            {
                Assert.Equal(real.Outputs[i].ScriptPubKey.ToHex(), built.Unsigned.Outputs[i].ScriptPubKey.ToHex());
                Assert.Equal(real.Outputs[i].Value, built.Unsigned.Outputs[i].Value);
            }
            Assert.Equal(change.ScriptPubKey, built.Unsigned.Outputs[3].ScriptPubKey);
            if (v.FeeRateIsDefault == true)
            {
                Assert.Equal(change.Value, built.Unsigned.Outputs[3].Value);
                Assert.Equal(v.FeeSats, built.FeeSats);
            }
        }
    }

    [Fact]
    public void ValidMint_HasCoresLayout()
    {
        var req = Mint(out var owner, out _);
        var built = Assert.IsType<BuildResult.Built>(MintBuilder.Build(req));
        var tx = built.Unsigned;

        Assert.Equal(0x01000770u, tx.Version);
        Assert.Equal(4, tx.Outputs.Count);
        var unlock = 1_000 + 240 + 100;
        Assert.Equal(CollateralScript.For(unlock, 10_000, req.OwnerKey).ScriptPubKey, tx.Outputs[0].ScriptPubKey);
        Assert.Equal(600_000_000, tx.Outputs[0].Value.Satoshi);
        Assert.Equal(Money.Zero, tx.Outputs[1].Value);
        Assert.Equal(DigiDollarScripts.CreateOutputScript(owner.PubKey.TaprootInternalKey.GetTaprootFullPubKey().OutputKey.ToBytes()),
            tx.Outputs[1].ScriptPubKey);
        Assert.True(DigiDollarScripts.IsDdDataOutput(tx.Outputs[2].ScriptPubKey));
        Assert.Equal(req.ChangeAddress!.ScriptPubKey, tx.Outputs[3].ScriptPubKey);
        // The Qt wallet's mint rate puts a one-input mint far under 0.1 DGB, so it pays the floor, like mainnet mints.
        Assert.Equal(DigiDollarFeeEstimator.MintFee(tx), built.FeeSats);
        Assert.Equal(10_000_000, built.FeeSats);
        Assert.Equal(2_000_000_000 - 600_000_000 - built.FeeSats, built.DgbChangeSats);
        Assert.Equal(2_000_000_000, tx.Outputs.Sum(o => o.Value.Satoshi) + built.FeeSats);
        Assert.Null(built.DdChangeCents);
        Assert.Single(built.SpentOutputs);
    }

    [Fact]
    public void TierZero_DataOutputUsesOp0()
    {
        var built = Assert.IsType<BuildResult.Built>(MintBuilder.Build(Mint(out _, out _)));
        var data = built.Unsigned.Outputs[2].ScriptPubKey.ToBytes();
        // ... <unlock push> OP_0 <0x20 owner32>
        Assert.Equal(0x00, data[^34]);
        Assert.Equal(0x20, data[^33]);
    }

    /// <summary>Core's first-pass fee: the mint without its change output.</summary>
    internal static long FeeWithoutChange(MintRequest req)
    {
        var built = Assert.IsType<BuildResult.Built>(MintBuilder.Build(req with
        {
            FundingCoins = [req.FundingCoins[0] with { ValueSats = req.CollateralSats + 1_000_000_000 }],
        }));
        var skeleton = built.Unsigned.Clone();
        skeleton.Outputs.RemoveAt(3);
        return DigiDollarFeeEstimator.MintFee(skeleton);
    }

    [Fact]
    public void ChangeBelowDust_GoesToTheFee()
    {
        var req = Mint(out _, out _);
        var f0 = FeeWithoutChange(req);
        req = req with { FundingCoins = [req.FundingCoins[0] with { ValueSats = req.CollateralSats + f0 + 999 }] };
        var built = Assert.IsType<BuildResult.Built>(MintBuilder.Build(req));
        Assert.Equal(3, built.Unsigned.Outputs.Count);
        Assert.Equal(f0 + 999, built.FeeSats);
        Assert.Null(built.DgbChangeSats);
    }

    [Fact]
    public void ChangeAtTheDustThreshold_IsKept_BecauseTheFloorDoesntMove()
    {
        var req = Mint(out _, out _);
        var f0 = FeeWithoutChange(req);
        Assert.Equal(10_000_000, f0);
        // Adding the change output doesn't lift the fee off the 0.1 DGB floor, so change of exactly 1,000 sats stays.
        req = req with { FundingCoins = [req.FundingCoins[0] with { ValueSats = req.CollateralSats + f0 + 1_000 }] };
        var built = Assert.IsType<BuildResult.Built>(MintBuilder.Build(req));
        Assert.Equal(10_000_000, built.FeeSats);
        Assert.Equal(1_000, built.DgbChangeSats);
        Assert.Equal(4, built.Unsigned.Outputs.Count);
    }

    [Theory]
    [InlineData(9_999)]
    [InlineData(10_000_001)]
    public void AmountOutOfRange(long cents)
    {
        var req = Mint(out _, out _) with { PrincipalCents = cents };
        Assert.Equal(RefusalReasons.AmountOutOfRange, Refusal(MintBuilder.Build(req)));
    }

    [Fact]
    public void UnknownTier() =>
        Assert.Equal(RefusalReasons.UnknownTier, Refusal(MintBuilder.Build(Mint(out _, out _) with { Tier = 10 })));

    [Fact]
    public void QuoteMismatch()
    {
        var req = Mint(out _, out _);
        Assert.Equal(RefusalReasons.QuoteMismatch, Refusal(MintBuilder.Build(req with { Quote = req.Quote with { Tier = 1 } })));
        Assert.Equal(RefusalReasons.QuoteMismatch, Refusal(MintBuilder.Build(req with { Quote = req.Quote with { PrincipalCents = 20_000 } })));
    }

    [Fact]
    public void QuoteStale_AtFiveBlocks_ButFineAtFour()
    {
        var req = Mint(out _, out _);
        Assert.Equal(RefusalReasons.QuoteStale, Refusal(MintBuilder.Build(req with { BuildHeight = req.Quote.Height + 5 })));
        Assert.IsType<BuildResult.Built>(MintBuilder.Build(req with { BuildHeight = req.Quote.Height + 4 }));
    }

    [Fact]
    public void CollateralBelowRequirement_OrDust()
    {
        var req = Mint(out _, out _);
        Assert.Equal(RefusalReasons.CollateralBelowRequirement,
            Refusal(MintBuilder.Build(req with { CollateralSats = req.Quote.MinimumSats - 1 })));
        var tiny = req with { Quote = req.Quote with { MinimumSats = 1 }, CollateralSats = 545 };
        Assert.Equal(RefusalReasons.CollateralBelowRequirement, Refusal(MintBuilder.Build(tiny)));
    }

    [Fact]
    public void MultisigFunding_IsRefused()
    {
        var req = Mint(out _, out _);
        var multisig = PayToMultiSigTemplate.Instance.GenerateScriptPubKey(2, new Key().PubKey, new Key().PubKey);
        var p2wsh = new CoinInput(new OutPoint(SyntheticDd.RandomTxid(), 0), 2_000_000_000, multisig.WitHash.ScriptPubKey);
        var p2sh = new CoinInput(new OutPoint(SyntheticDd.RandomTxid(), 0), 2_000_000_000, multisig.Hash.ScriptPubKey);
        Assert.Equal(RefusalReasons.MultisigNotSupported, Refusal(MintBuilder.Build(req with { FundingCoins = [p2wsh] })));
        Assert.Equal(RefusalReasons.MultisigNotSupported, Refusal(MintBuilder.Build(req with { FundingCoins = [p2sh] })));
    }

    [Fact]
    public void InsufficientFunds()
    {
        var req = Mint(out _, out _, funding: 600_000_000 + 9_999_999); // below even the 0.1 DGB floor
        Assert.Equal(RefusalReasons.InsufficientFunds, Refusal(MintBuilder.Build(req)));
        Assert.Equal(RefusalReasons.InsufficientFunds, Refusal(MintBuilder.Build(req with { FundingCoins = [] })));
    }

    [Fact]
    public void NoChangeAddress_WrongNetwork_InvalidOwnerKey()
    {
        var req = Mint(out _, out _);
        Assert.Equal(RefusalReasons.NoChangeAddress, Refusal(MintBuilder.Build(req with { ChangeAddress = null })));
        Assert.Equal(RefusalReasons.WrongNetwork,
            Refusal(MintBuilder.Build(req with { ChangeAddress = ChangeAddress(DigiDollarConsensus.Mainnet) })));
        Assert.Equal(RefusalReasons.InvalidOwnerKey, Refusal(MintBuilder.Build(req with { OwnerKey = new byte[32] })));
        Assert.Equal(RefusalReasons.InvalidOwnerKey, Refusal(MintBuilder.Build(req with { OwnerKey = new byte[31] })));
    }

    [Fact]
    public void FeeAboveHalfTheInputs_IsRefused()
    {
        // A tiny collateral funded by just enough coins: the fee is most of the inputs.
        var req = Mint(out _, out _) with { CollateralSats = 546 };
        req = req with { Quote = req.Quote with { MinimumSats = 546 } };
        var f0 = FeeWithoutChange(req);
        req = req with { FundingCoins = [req.FundingCoins[0] with { ValueSats = 546 + f0 + 2_000 }] };
        Assert.Equal(RefusalReasons.FeeTooHigh, Refusal(MintBuilder.Build(req)));
    }

    [Fact]
    public void DuplicateCoins_AreRefused()
    {
        var req = Mint(out _, out _);
        Assert.Equal(RefusalReasons.DuplicateInput, Refusal(MintBuilder.Build(req with { FundingCoins = [req.FundingCoins[0], req.FundingCoins[0]] })));
    }

    [Fact]
    public void Refusals_NeverCarryATransaction() =>
        Assert.DoesNotContain(typeof(BuildResult.Refused).GetProperties(), p => p.PropertyType == typeof(Transaction));

    [Fact]
    public void MinimumOutputGuard_CantTriggerForAMint() =>
        Assert.True(DigiDollarConsensus.Regtest.MinMintCents > DigiDollarConsensus.Regtest.MinOutputCents);
}
