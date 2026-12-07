namespace DigiByte.Crypto.DigiDollar;

/// <summary>
/// One DigiDollar lock tier: its index in DigiByte Core's <c>collateralRatios</c>, the lock length in blocks and the base
/// collateral ratio in percent (spec 015, research R3; <c>src/consensus/digidollar.h</c> @ v9.26.7).
/// </summary>
public sealed record LockTier(int Index, int LockBlocks, int RatioPercent);
