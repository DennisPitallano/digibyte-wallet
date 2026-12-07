using DigiByte.Crypto.DigiDollar;
using DigiByte.Crypto.DigiDollar.Models;
using DigiByte.Crypto.Transactions;
using NBitcoin;

namespace DigiByte.Crypto.Tests.DigiDollar;

/// <summary>Request factories for builder and signer tests. Keys are generated per test run and never written anywhere.</summary>
internal static class BuilderTestKit
{
    public static readonly DigiDollarNetwork Reg = DigiDollarConsensus.Regtest;

    public static CollateralQuote Quote(long cents, int tier, int height, long minimum = 500_000_000, int health = 200) =>
        new(cents, tier, 6_310, health, CollateralCalculator.FactorBps(health),
            CollateralCalculator.EffectiveRatio(DigiDollarConsensus.TierByIndex(tier)!, health),
            minimum, CollateralCalculator.WithWalletMargin(minimum), height);

    public static (CoinInput Coin, Key Key) P2wpkhCoin(long sats)
    {
        var key = new Key();
        return (new CoinInput(new OutPoint(SyntheticDd.RandomTxid(), 0), sats, key.PubKey.WitHash.ScriptPubKey), key);
    }

    public static (CoinInput Coin, Key Key) P2trCoin(long sats)
    {
        var key = new Key();
        var spk = key.PubKey.TaprootInternalKey.GetTaprootFullPubKey().OutputKey.ScriptPubKey;
        return (new CoinInput(new OutPoint(SyntheticDd.RandomTxid(), 1), sats, spk), key);
    }

    public static BitcoinAddress ChangeAddress(DigiDollarNetwork? n = null) =>
        new Key().PubKey.WitHash.GetAddress((n ?? Reg).Network);

    public static MintRequest Mint(out Key owner, out IReadOnlyList<Key> fundingKeys, long cents = 10_000, int tier = 0,
        int height = 1_000, long collateral = 600_000_000, long funding = 2_000_000_000)
    {
        owner = new Key();
        var (coin, key) = P2wpkhCoin(funding);
        fundingKeys = [key];
        return new MintRequest(cents, tier, height, owner.PubKey.TaprootInternalKey.ToBytes(), Quote(cents, tier, height),
            collateral, [coin], ChangeAddress(), Reg);
    }

    /// <summary>A vault that exists on chain, built by <see cref="MintBuilder"/>, with its owner key.</summary>
    public static VaultFacts Vault(out Key owner, long cents = 10_000, int tier = 0, int buildHeight = 1_000, long collateral = 600_000_000)
    {
        var req = Mint(out owner, out _, cents, tier, buildHeight, collateral);
        var built = Assert.IsType<BuildResult.Built>(MintBuilder.Build(req));
        return Assert.IsType<ReadResult.Mint>(VaultReader.Read(built.Unsigned, Reg)).Facts;
    }

    public static (DdCoinInput Coin, Key Key) DdCoin(long cents)
    {
        var key = new Key();
        var spk = DigiDollarScripts.CreateOutputScript(key.PubKey.TaprootInternalKey.GetTaprootFullPubKey().OutputKey.ToBytes());
        return (new DdCoinInput(new OutPoint(SyntheticDd.RandomTxid(), 0), 0, spk, cents), key);
    }

    public static RedeemRequest Redeem(VaultFacts vault, out IReadOnlyList<Key> ddKeys, out IReadOnlyList<Key> feeKeys,
        long[]? ddCents = null, int health = 150, long? burn = null, long feeSats = 50_000_000, int? buildHeight = null)
    {
        var dd = (ddCents ?? [vault.PrincipalCents]).Select(DdCoin).ToList();
        var fee = P2wpkhCoin(feeSats);
        ddKeys = dd.Select(d => d.Key).ToList();
        feeKeys = [fee.Key];
        return new RedeemRequest(vault, buildHeight ?? vault.UnlockHeight, health,
            burn ?? EmergencyBurnCalculator.Required(vault.PrincipalCents, health),
            dd.Select(d => d.Coin).ToList(), [fee.Coin], ChangeAddress(), ChangeAddress(), Reg);
    }
}
