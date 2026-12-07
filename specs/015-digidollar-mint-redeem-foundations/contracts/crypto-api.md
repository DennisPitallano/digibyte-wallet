# Contract: cryptography layer API (`DigiByte.Crypto.DigiDollar`)

These are the public surfaces later specs (016, 017) build on. Every member is pure: no I/O, no clock, no hidden randomness (FR-012). The types are in [data-model.md](../data-model.md). The C# shapes are given only to fix names and inputs; the implementation decides the details.

## Consensus tables

```csharp
static class DigiDollarConsensus
{
    LockTier? TierByIndex(int index);
    LockTier? TierByLockBlocks(int blocks);
    int UnlockHeight(int buildHeight, LockTier tier);          // build + lockBlocks + 100
    int LastMintableHeight(int unlockHeight, LockTier tier);   // unlock − lockBlocks
    DigiDollarNetwork For(Network network);                    // mainnet, testnet26, regtest
}
```

## Collateral script

```csharp
sealed class CollateralScript
{
    static CollateralScript For(int unlockHeight, long principalCents, ReadOnlySpan<byte> ownerXOnly);
    Script ScriptPubKey { get; }        // P2TR
    TapScript NormalLeaf { get; }
    TapScript ErrLeaf { get; }
    byte[] NormalControlBlock { get; }
}
```

Tested against the golden vectors' collateral outputs (byte-equal `ScriptPubKey`) and against a hand-computed BIP341 tree.

## Calculators

```csharp
static class CollateralCalculator
{
    int FactorBps(int health);                                     // 20000 / 15000 / 12500 / 10000
    int EffectiveRatio(LockTier tier, int health);                 // ceil(base × bps / 10000)
    long RequiredSats(long cents, LockTier tier, int health, long priceMicroUsd);
    long WithWalletMargin(long requiredSats);                      // floor(x × 101 / 100)
    CollateralQuoteResult CheckQuote(CollateralEstimate estimate); // Quote | NoQuote(reason)
}

static class EmergencyBurnCalculator
{
    int RatioBps(int health);                                      // 10000 / 9500 / 9000 / 8500 / 8000
    long Required(long principalCents, int health);                // ceil(p × 10000 / bps), cap check
}

static class DigiDollarFeeEstimator
{
    long EstimateVSize(Transaction unsigned);                      // Core EstimateTransactionVSize
    long Fee(Transaction unsigned, long feeRatePerKb = 35_000_000); // max(vsize × rate / 1000, 10_000_000); redeems
    long MintFee(Transaction unsigned);                            // Fee at the Qt wallet's mint rate, 500_000 sat/kB
}
```

## Builders

```csharp
static class MintBuilder   { BuildResult Build(MintRequest request); }
static class RedeemBuilder { BuildResult Build(RedeemRequest request); }
```

- Output order, sequences, lock time and the two-pass fee are as in research R1 and R4.
- Every refusal reason in data-model.md has a test (FR-015, SC-003).
- A refusal returns no transaction.

## Signer

```csharp
static class DigiDollarSigner
{
    // Mint: key-path / P2WPKH signing of the funding inputs.
    Transaction SignMint(Transaction unsigned, IReadOnlyList<TxOut> spent, IReadOnlyList<Key> fundingKeys);

    // Redeem: input 0 through the Normal leaf with the UNTWEAKED owner key; DD and fee inputs by key path.
    Transaction SignRedeem(Transaction unsigned, IReadOnlyList<TxOut> spent,
                           CollateralScript collateral, Key ownerUntweaked,
                           IReadOnlyList<Key> ddKeys, IReadOnlyList<Key> feeKeys);
}
```

Negative tests:
- The tweaked owner key used on input 0 gives a signature that doesn't verify.
- A wrong owner key is refused before signing: its x-only key differs from `collateral`'s.
- The ERR leaf is never used.
- Missing spent outputs are refused.

## Reader

```csharp
static class VaultReader
{
    ReadResult Read(Transaction tx, DigiDollarNetwork network);
    // For redeems, burned cents need the DD input amounts:
    ReadResult Read(Transaction tx, DigiDollarNetwork network, Func<OutPoint, long?> ddInputCents);
}
```

- Every golden vector decodes to its recorded facts (SC-002).
- Builder output read back equals the builder's inputs (Story 3, acceptance 5).
- Each malformed case in data-model.md returns `Invalid(reason)` and never returns a vault.

## Key derivation addition

`DigiDollarKeyDerivation` gains a way to get the **untweaked** private key and x-only public key for external index `i` on a given coin type. It's used for owner keys (FR-010a) and for restore lookups. Choosing the index and counting it toward the unused-address limit is spec 016's job. It covers coin types 20 and 0 on mainnet, and 1 on testnet.

Tests check the derived owner key and the tweaked receive key against Core's vectors (spec 001), plus the wrong-network and wrong-coin-type negative paths.
