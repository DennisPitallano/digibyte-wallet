# Contract: `IDdMintDisplay` (spec 040)

This is the read-only view of a mint that the display components need. The real `DigiDollarMintViewModel` implements it with no change in behaviour. The guide's `DemoMintDisplay` implements it with sample data and no services.

## Interface

Its members are exactly the ones `DdTierPicker`, `DdQuoteRing` and `DdMintPricing` read today.

```text
public interface IDdMintDisplay
{
    bool        Trial { get; }
    long?       AvailableSats { get; }
    MintQuote?  Quote { get; }
    TimeSpan    QuoteLeft { get; }
    bool        QuoteExpired { get; }
    bool        WatchingOracle { get; }
    CultureInfo Culture { get; }
    bool        IsDemo { get; }                       // real VM: false

    long? EstimateCollateralSats(LockTier tier);
    bool  EstimateShort(LockTier tier);
    string Dgb(long sats);
}
```

## Component changes

| Component | Change | Behaviour in the real flow |
|---|---|---|
| `DdTierPicker` | `Vm` typed `IDdMintDisplay` | unchanged |
| `DdQuoteRing` | `Vm` typed `IDdMintDisplay` | unchanged. In a demo the ring is driven by the player and `OnExpired` is never raised |
| `DdMintPricing` | `Vm` typed `IDdMintDisplay`; when `Vm.IsDemo`, render a "Sample price, [month year]" row instead of `DdOracleCard` | unchanged (the oracle card is shown as before) |

Static members the components call on the class (`DigiDollarMintViewModel.QuoteLife`, `CompactDgb`, `QuickPicksCents`) stay where they are. They are pure.

## Rules

- `DemoMintDisplay` MUST NOT take a mint service, node API, oracle feed or wallet in its constructor. Its only inputs are a `MintWorkedExample` and a `CultureInfo` (enforced by `GuideIsolationTests`).
- Adding a member to `IDdMintDisplay` requires both implementations. The demo MUST NOT return live wallet data (for example `AvailableSats` is always null).
- The existing mint tests MUST pass unchanged after the re-typing (regression gate for "no behaviour change").
