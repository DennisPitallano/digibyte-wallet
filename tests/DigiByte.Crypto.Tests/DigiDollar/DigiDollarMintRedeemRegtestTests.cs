using DigiByte.Crypto.DigiDollar;
using DigiByte.Crypto.DigiDollar.Models;
using DigiByte.Crypto.Transactions;
using DigiByte.Tests.Shared;
using NBitcoin;
using Xunit.Abstractions;

namespace DigiByte.Crypto.Tests.DigiDollar;

/// <summary>
/// Spec 015 T034 (FR-013a, SC-004): a real DigiByte Core v9.26.7 regtest node accepts mints and redeems built and signed by
/// <see cref="MintBuilder"/>, <see cref="RedeemBuilder"/> and <see cref="DigiDollarSigner"/>, and rejects the invalid ones.
/// Opt-in: <c>DD_REGTEST=1</c> with the <c>docker-compose.yml</c> regtest node running; runs in the <c>digidollar-regtest</c>
/// CI job. Skipped (passes trivially) otherwise. Regtest only (FR-025); keys are generated per run (FR-026).
/// </summary>
[Trait("Category", "DdRegtest")]
[Collection(RegtestCollection.Name)]
public class DigiDollarMintRedeemRegtestTests(ITestOutputHelper output)
{
    private const string Wallet = "dd015-builders";

    [Fact]
    public async Task EveryTier_Mints_AndTierZero_RedeemsFullAndWithChange()
    {
        if (!RegtestNode.Enabled) return;
        using var node = new RegtestNode();
        var dd = new RegtestDd(node, Wallet);
        await dd.SetUpAsync();

        var minted = new List<RegtestDd.Minted>();
        for (var tier = 0; tier <= 9; tier++)
        {
            var m = await dd.MintAsync(10_000, tier);
            var conf = (await node.GetRawTransactionAsync(m.Txid))["confirmations"]?.GetValue<int>() ?? 0;
            Assert.True(conf >= 1, $"tier {tier} mint {m.Txid} did not confirm");
            output.WriteLine($"tier {tier}: {m.Txid}");
            minted.Add(m);
        }

        // Full redeem of the tier-0 vault once the tip reaches its unlock height.
        var t0 = minted[0];
        var tip = await node.GetBlockCountAsync();
        if (tip < t0.Vault.UnlockHeight) await dd.MineAsync(t0.Vault.UnlockHeight - tip);
        var health = await dd.HealthAsync();
        var (full, _) = await dd.RedeemAsync(t0, [t0.DdOutput], [t0.Owner], health);
        var fullTxid = await node.SendRawTransactionAsync(full.ToHex());
        await dd.MineAsync(1);
        await dd.AssertConfirmedAsync(fullTxid);
        output.WriteLine($"full redeem: {fullTxid}");

        // A second tier-0 vault redeemed with DigiDollar change: its own DD plus $5.00 received from the node wallet.
        var withChange = await dd.MintAsync(10_000, 0);
        var extra = await dd.ReceiveDdAsync(withChange.Owner, 500);
        tip = await node.GetBlockCountAsync();
        if (tip < withChange.Vault.UnlockHeight) await dd.MineAsync(withChange.Vault.UnlockHeight - tip);
        health = await dd.HealthAsync();
        var (changeTx, built) = await dd.RedeemAsync(withChange, [withChange.DdOutput, extra], [withChange.Owner, withChange.Owner], health);
        Assert.Equal(500, built.DdChangeCents);
        var changeTxid = await node.SendRawTransactionAsync(changeTx.ToHex());
        await dd.MineAsync(1);
        await dd.AssertConfirmedAsync(changeTxid);
        output.WriteLine($"redeem with change: {changeTxid}");
    }

    [Fact]
    public async Task InvalidRedeems_AreRejected()
    {
        if (!RegtestNode.Enabled) return;
        using var node = new RegtestNode();
        var dd = new RegtestDd(node, Wallet);
        await dd.SetUpAsync();

        // Before unlock: the builder is told the vault is unlocked, the node knows better.
        var early = await dd.MintAsync(10_000, 0);
        var health = await dd.HealthAsync();
        var (tooEarly, _) = await dd.RedeemAsync(early, [early.DdOutput], [early.Owner], health, buildHeight: early.Vault.UnlockHeight);
        var verdict = await node.TestMempoolAcceptAsync(tooEarly.ToHex());
        Assert.False(verdict.Allowed);
        output.WriteLine($"before unlock: {verdict.RejectReason}");

        var longTier = await dd.MintAsync(10_000, 9);
        var (longEarly, _) = await dd.RedeemAsync(longTier, [longTier.DdOutput], [longTier.Owner], health, buildHeight: longTier.Vault.UnlockHeight);
        verdict = await node.TestMempoolAcceptAsync(longEarly.ToHex());
        Assert.False(verdict.Allowed);
        output.WriteLine($"tier 9 before unlock: {verdict.RejectReason}");

        // After unlock: a wrong nLockTime, and the collateral paying the fee, are both rejected.
        var tip = await node.GetBlockCountAsync();
        if (tip < early.Vault.UnlockHeight) await dd.MineAsync(early.Vault.UnlockHeight - tip);
        var (_, built) = await dd.RedeemAsync(early, [early.DdOutput], [early.Owner], await dd.HealthAsync());

        // Each re-signed variant spends a fresh fee coin, since the built one may already be spent.
        var (feeCoin, realFeeKey) = await dd.FundAsync(100_000_000);
        var wrongLock = built.Unsigned.Clone();
        wrongLock.Inputs[^1].PrevOut = feeCoin.Outpoint;
        var spent = built.SpentOutputs.ToList();
        spent[^1] = feeCoin.ToTxOut();
        wrongLock.LockTime = new LockTime(early.Vault.UnlockHeight - 1);
        verdict = await node.TestMempoolAcceptAsync(RegtestDd.Sign(wrongLock, spent, early, [early.Owner], realFeeKey).ToHex());
        Assert.False(verdict.Allowed);
        output.WriteLine($"wrong nLockTime: {verdict.RejectReason}");

        // Collateral pays the fee: no fee input, and the collateral return is short by the fee.
        var noFee = built.Unsigned.Clone();
        noFee.Inputs.RemoveAt(noFee.Inputs.Count - 1);
        while (noFee.Outputs.Count > 1) noFee.Outputs.RemoveAt(noFee.Outputs.Count - 1);
        noFee.Outputs[0].Value -= Money.Satoshis(20_000_000);
        verdict = await node.TestMempoolAcceptAsync(RegtestDd.Sign(noFee, built.SpentOutputs.Take(2).ToList(), early, [early.Owner]).ToHex());
        Assert.False(verdict.Allowed);
        Assert.Contains("bad-collateral-release", verdict.RejectReason ?? "");
        output.WriteLine($"collateral pays fee: {verdict.RejectReason}");
    }

    [Fact]
    public async Task BelowFullHealth_OnlyTheEmergencyBurnIsAccepted()
    {
        if (!RegtestNode.Enabled) return;
        using var node = new RegtestNode();
        var dd = new RegtestDd(node, Wallet);
        await dd.SetUpAsync();

        var m = await dd.MintAsync(10_000, 0);
        var extra = await dd.ReceiveDdAsync(m.Owner, 5_000); // enough for a 125% burn plus change
        var tip = await node.GetBlockCountAsync();
        if (tip < m.Vault.UnlockHeight) await dd.MineAsync(m.Vault.UnlockHeight - tip);

        // Drop the price until health is below 100% and the ERR ratio is ready.
        await node.SetMockOraclePriceAsync(100); // Core's lowest mock price
        int? errBps = null;
        for (var i = 0; i < 50 && errBps is null; i++)
        {
            await dd.MineAsync(1);
            var err = RegtestDd.Err(await node.GetProtectionStatusAsync());
            errBps = err?["err_ratio_bps"]?.GetValue<int?>();
        }
        Assert.NotNull(errBps);
        var health = await dd.HealthAsync();
        Assert.True(health < 100, $"health is {health}%");

        // A normal (principal-only) burn is rejected.
        var (normal, _) = await dd.RedeemAsync(m, [m.DdOutput, extra], [m.Owner, m.Owner], health: 100);
        var verdict = await node.TestMempoolAcceptAsync(normal.ToHex());
        Assert.False(verdict.Allowed);
        Assert.Contains("burn", verdict.RejectReason ?? "", StringComparison.OrdinalIgnoreCase); // Core: bad-collateral-release-partial-burn
        output.WriteLine($"normal burn under ERR: {verdict.RejectReason}");

        // One cent short of the emergency burn is rejected: raise the change by one cent and re-sign.
        var (_, built) = await dd.RedeemAsync(m, [m.DdOutput, extra], [m.Owner, m.Owner], health);
        Assert.True(built.DdChangeCents > 0);
        var (fee, feeKey) = await dd.FundAsync(100_000_000);
        var shortBurn = built.Unsigned.Clone();
        shortBurn.Inputs[^1].PrevOut = fee.Outpoint;
        var spent = built.SpentOutputs.ToList();
        spent[^1] = fee.ToTxOut();
        var dataIdx = shortBurn.Outputs.FindIndex(o => DigiDollarScripts.IsDdDataOutput(o.ScriptPubKey));
        shortBurn.Outputs[dataIdx].ScriptPubKey = RedeemBuilder.DataOutput(built.DdChangeCents!.Value + 1);
        verdict = await node.TestMempoolAcceptAsync(RegtestDd.Sign(shortBurn, spent, m, [m.Owner, m.Owner], feeKey).ToHex());
        Assert.False(verdict.Allowed);
        output.WriteLine($"one cent short: {verdict.RejectReason}");

        // The full emergency redeem confirms. Its hex is the redeem-err golden vector (T019).
        var (emergency, _) = await dd.RedeemAsync(m, [m.DdOutput, extra], [m.Owner, m.Owner], health);
        var txid = await node.SendRawTransactionAsync(emergency.ToHex());
        await dd.MineAsync(1);
        await dd.AssertConfirmedAsync(txid);
        output.WriteLine($"emergency redeem {txid} at health {health}% (bps {errBps}): {emergency.ToHex()}");

        await node.SetMockOraclePriceAsync(RegtestDd.BasePrice);
    }
}
