using DigiByte.Crypto.Networks;
using NBitcoin;

namespace DigiByte.Crypto.DigiDollar;

/// <summary>
/// The DigiDollar parameters a builder, reader or calculator works on for one network (data-model.md "DigiDollarNetwork").
/// </summary>
public sealed record DigiDollarNetwork(
    Network Network,
    string Name,
    long MinOutputCents,
    long MinMintCents,
    long MaxMintCents,
    int ConfirmationBufferBlocks,
    int DdCoinType)
{
    public bool IsMainnet => Name == "mainnet";
}

/// <summary>
/// DigiDollar consensus tables and constants from DigiByte Core v9.26.7 (spec 015, research R3 and R6).
/// The tier table is the same on mainnet, testnet26 and regtest (<c>src/consensus/digidollar.h</c>, <c>collateralRatios</c>).
/// Pure: no I/O, no clock (FR-012).
/// </summary>
public static class DigiDollarConsensus
{
    /// <summary>Core's <c>MIN_DD_TX_FEE</c>: 0.1 DGB.</summary>
    public const long MinDdTxFee = 10_000_000;

    /// <summary>Core's <c>MIN_DD_FEE_RATE</c> in sat/kB, used for redeems.</summary>
    public const long MinDdFeeRate = 35_000_000;

    /// <summary>
    /// The rate Core's Qt wallet passes to the mint builder, in sat/kB (<c>src/qt/walletmodel.cpp:985</c> @ v9.26.7). Any
    /// normal mint then comes to less than <see cref="MinDdTxFee"/>, so it pays the 0.1 DGB floor, as mainnet mints do.
    /// </summary>
    public const long QtMintFeeRate = 500_000;

    /// <summary>Change below this many sats goes to the fee (Core's mint builder).</summary>
    public const long DustThreshold = 1_000;

    /// <summary>The smallest collateral output Core will build.</summary>
    public const long CollateralDust = 546;

    /// <summary>A fee above this share of the inputs is refused.</summary>
    public const decimal MaxFeeRatio = 0.5m;

    /// <summary>Blocks added to the lock length when a mint's unlock height is set (<c>MINT_LOCK_CONFIRMATION_BUFFER_BLOCKS</c>).</summary>
    public const int MintLockConfirmationBufferBlocks = 100;

    /// <summary>Core's <c>MAX_MONEY</c> in sats.</summary>
    public const long MaxMoney = 21_000_000_000L * 100_000_000L;

    private static readonly LockTier[] Tiers =
    [
        new(0, 240, 1000),
        new(1, 172_800, 500),
        new(2, 518_400, 400),
        new(3, 1_036_800, 350),
        new(4, 2_102_400, 300),
        new(5, 4_204_800, 275),
        new(6, 6_307_200, 250),
        new(7, 10_512_000, 225),
        new(8, 14_716_800, 212),
        new(9, 21_024_000, 200),
    ];

    public static IReadOnlyList<LockTier> AllTiers => Tiers;

    public static LockTier? TierByIndex(int index) => index is >= 0 and < 10 ? Tiers[index] : null;

    public static LockTier? TierByLockBlocks(int blocks) => Array.Find(Tiers, t => t.LockBlocks == blocks);

    /// <summary>The unlock height a mint built at <paramref name="buildHeight"/> commits to: build + lock blocks + 100.</summary>
    public static int UnlockHeight(int buildHeight, LockTier tier)
    {
        ArgumentNullException.ThrowIfNull(tier);
        return checked(buildHeight + tier.LockBlocks + MintLockConfirmationBufferBlocks);
    }

    /// <summary>The last height a mint with this unlock height can be mined at: unlock − lock blocks.</summary>
    public static int LastMintableHeight(int unlockHeight, LockTier tier)
    {
        ArgumentNullException.ThrowIfNull(tier);
        return unlockHeight - tier.LockBlocks;
    }

    private static readonly Lazy<DigiDollarNetwork> MainnetParams = new(() =>
        new DigiDollarNetwork(DigiByteNetworkSet.Instance.Mainnet, "mainnet", 100, 10_000, 10_000_000, MintLockConfirmationBufferBlocks, 20));

    private static readonly Lazy<DigiDollarNetwork> TestnetParams = new(() =>
        new DigiDollarNetwork(DigiByteNetworkSet.Instance.Testnet, "testnet", 100, 10_000, 10_000_000, MintLockConfirmationBufferBlocks, 1));

    private static readonly Lazy<DigiDollarNetwork> RegtestParams = new(() =>
        new DigiDollarNetwork(DigiByteNetworkSet.Instance.Regtest, "regtest", 100, 10_000, 10_000_000, MintLockConfirmationBufferBlocks, 1));

    public static DigiDollarNetwork Mainnet => MainnetParams.Value;

    public static DigiDollarNetwork Testnet => TestnetParams.Value;

    public static DigiDollarNetwork Regtest => RegtestParams.Value;

    /// <summary>The parameters for a DigiByte network (mainnet, testnet26 or regtest).</summary>
    public static DigiDollarNetwork For(Network network)
    {
        ArgumentNullException.ThrowIfNull(network);
        if (network == DigiByteNetworkSet.Instance.Mainnet) return Mainnet;
        if (network == DigiByteNetworkSet.Instance.Testnet) return Testnet;
        if (network == DigiByteNetworkSet.Instance.Regtest) return Regtest;
        throw new ArgumentException($"'{network.Name}' is not a DigiByte network.", nameof(network));
    }
}
