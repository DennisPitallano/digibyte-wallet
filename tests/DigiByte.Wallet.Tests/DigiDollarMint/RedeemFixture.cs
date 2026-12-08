using DigiByte.Crypto.DigiDollar;
using DigiByte.Crypto.KeyGeneration;
using DigiByte.Wallet.Models;
using DigiByte.Wallet.Services;
using static DigiByte.Wallet.Tests.DigiDollarMint.VaultTrackerTests;

namespace DigiByte.Wallet.Tests.DigiDollarMint;

/// <summary>A mined vault at its unlock height, with DigiDollar on its owner address and one DGB coin for the fee.</summary>
internal sealed record RedeemCase(MintTestEnv Env, MintAttempt Attempt, string OwnerAddress, string OwnerScriptHex)
{
    public VaultKey Key => new(Attempt.Txid, 0);

    public DigiDollarUtxo Dd(int n, long cents, int confirmations = 10) =>
        new($"{n:x4}".PadLeft(64, 'd'), 1, OwnerAddress, cents, OwnerScriptHex, 0, confirmations);

    public void SetDd(params long[] cents) =>
        Env.Api.Utxos[OwnerAddress] = cents.Select((c, i) => Dd(i, c)).ToList();

    public void SetNeeds(int health, bool canRedeem = true, string? reason = null, long? burn = null, int? ratio = null) =>
        Env.Api.Needs[(Attempt.Txid, 0)] = DdRead<RedeemNeeds>.Of(RedeemFixture.Needs(Attempt, Env.Api.Height, health, canRedeem, reason, burn, ratio));

    public async Task<PreparedRedeem> PrepareAsync() =>
        Assert.IsType<RedeemPrepResult.Prepared>(await Env.Service.PrepareRedeemAsync(Key)).Redeem;
}

internal static class RedeemFixture
{
    /// <summary>1 DGB: well above the 0.1 DGB floor fee.</summary>
    public const long FeeCoinSats = 100_000_000;

    public static RedeemNeeds Needs(MintAttempt a, int height, int health, bool canRedeem = true, string? reason = null,
        long? burn = null, int? ratio = null)
    {
        var bps = ratio ?? EmergencyBurnCalculator.RatioBps(health);
        var required = burn ?? EmergencyBurnCalculator.Required(a.AmountCents, health);
        return new RedeemNeeds(height, a.Txid, 0, a.AmountCents, a.UnlockHeight, a.UnlockHeight - height, canRedeem,
            canRedeem ? null : reason, canRedeem ? health : null, health < 100, canRedeem ? bps : null,
            canRedeem ? required : null, canRedeem ? required * 10_000 / a.AmountCents : null);
    }

    public static async Task<RedeemCase> UnlockableAsync(long[]? ddCents = null, int health = 300)
    {
        var (env, a) = await MintedAsync();
        env.Api.Height = a.UnlockHeight;
        env.Api.VaultsByKey[a.OwnerKeyHex] = [Node(a, "unlockable", 1001, 0)];
        await env.Service.RefreshVaultsAsync();

        // The mint's coins are spent; one fresh coin pays the redeem fee.
        env.Fees.Utxos.Clear();
        env.Fees.Add(9, FeeCoinSats);

        var owner = Assert.Single((await env.SavedAsync()).Addresses, x => x.Role == DigiDollarAddressRole.Owner);
        var key = env.Hd.Derive(DigiDollarChain.Receive, a.OwnerIndex);
        var rc = new RedeemCase(env, a, owner.Address, "5120" + Convert.ToHexString(key.OutputKey.ToBytes()).ToLowerInvariant());
        rc.SetDd(ddCents ?? [a.AmountCents]);
        rc.SetNeeds(health);
        return rc;
    }
}
