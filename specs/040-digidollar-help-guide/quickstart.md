# Quickstart: validating the DigiDollar guide (spec 040)

## Prerequisites

- .NET 10 SDK; the repo builds with `dotnet build`.
- Chrome or Edge for the DevTools checks.
- The local wallet dev server: `.claude/launch.json` configuration **`digibyte-web`**.
- For the "Mint for real" path, a testnet recovery-phrase wallet. Nothing is minted in these checks.

## 1. Automated checks

```powershell
dotnet build
```

```powershell
dotnet test tests/DigiByte.Wallet.Tests --filter "FullyQualifiedName~DigiDollarGuide|FullyQualifiedName~LocaleFiles|FullyQualifiedName~DigiDollarMint"
```

Expected: all pass.

| Suite | Proves |
|---|---|
| `GuideMathTests` | invariants 1–10 in [contracts/guide-math.md](contracts/guide-math.md): FR-010, FR-013–FR-018 |
| `GuideDemoScriptTests` | step order matches the real screens; mint 60 s ± 10, redeem 45 s ± 10, each step ≥ 5 s (FR-007, FR-007a) |
| `GuideRoutesTests` | `ch`/`step`/`from` parsing; an unsafe `from` is dropped; each Mint step and the Redeem review get the right link (FR-005, contracts/guide-routes.md) |
| `GuideOfferTests` | the offer shows once and never after Watch or Skip; a storage error means "don't show" (FR-005a) |
| `GuideIsolationTests` | no guide component injects a mint, redeem, node, oracle or wallet service (FR-008) |
| `LocaleFilesTests` (existing) | every `dd.guide.*` / `help.digidollar.*` key exists in both `en.json` and `es.json` (FR-022, SC-008) |
| Existing mint tests | the `IDdMintDisplay` re-typing changed nothing in the real flow |

## 2. Run the app

Start the preview with the `digibyte-web` launch configuration, then open `/help/digidollar`.

## 3. Scenarios

| # | Do | Expect | Covers |
|---|---|---|---|
| 1 | In a fresh profile with no wallet, open Help from the welcome screen and search "mint" | the DigiDollar topic appears; its link opens the guide; the hero animation plays once | Story 1, FR-003, FR-012a |
| 2 | Scroll the guide | the chapter bar marks the current chapter; tapping a chapter jumps to it | FR-001, FR-002 |
| 3 | Mint chapter → Play, then don't touch anything | Amount → Lock → Review → Confirm → Sealing → Success in about 60 s; "Demo — nothing is sent" is always visible | Story 2, FR-007a, FR-008 |
| 4 | During playback, touch the caption; then Next, Back, Replay | it pauses on touch; Next/Back move one step; Replay restarts | FR-007 |
| 5 | On the demo Lock step, tap the 10-year tile | the DGB to lock drops (200% vs 300%) and the unlock date moves | FR-009 |
| 6 | Numbers chapter: set $1,000, 1 year, health 115% | the factor line shows ×1.5 and every line recounts with the changed line highlighted; the figures equal what `GuideMathTests` asserts | Story 3, FR-013–FR-015 |
| 7 | Redeem chapter → Play; then turn on "Emergency rule" | normal: return $100. Emergency at 80%: return $125, with the band table showing 97% → $105.27 | Story 4, FR-010 |
| 8 | Vault chapter: tap each stage | the door shows confirming, locked, ready, opening, redeemed and expired, each labelled in text | Story 5, FR-011 |
| 9 | Wallet unlocked on testnet: on each Mint step tap "How is this calculated?", then Back | it lands on the matching chapter and step; back on Mint, the step, amount and lock period are unchanged | Story 6, FR-005 |
| 10 | Clear site data, unlock, open Mint | the "Watch a 1-minute demo" card shows above Amount. Tap Skip, leave and come back: it never shows again | FR-005a |
| 11 | Lock the wallet, open the guide, tap "Mint for real" | it goes to unlock, then to the Mint Amount step | FR-012a |
| 12 | Set `DigiDollar:ViewEnabled` to false in `wwwroot/appsettings.Development.json` and reload `/help/digidollar` | the banner "DigiDollar isn't available in this wallet yet" shows; the real-action buttons are gone; the demos still play | FR-003a |
| 13 | Spanish: Settings → Language → Español | every guide string is in Spanish; numbers use Spanish formatting | FR-022 |
| 14 | DevTools: Network panel, play every demonstration and use the calculator | no requests | FR-008, Constraints |
| 15 | DevTools → Rendering → "Emulate prefers-reduced-motion: reduce"; reload | no movement; end states shown; Play shows step 1 and only Next advances; nothing is missing | FR-021, SC-006 |
| 16 | DevTools → Application → Offline; reload `/help/digidollar` | the guide, demos and calculator all work | Edge cases |
| 17 | Device toolbar at 360 × 740 | no sideways scrolling; tables and the formula are readable | FR-023 |
| 18 | A screen reader (NVDA or VoiceOver) on the mint demo | each step's caption is read; figures are read once at their final value; controls are labelled | FR-023 |

## 4. Performance (SC-007)

1. DevTools → Performance → CPU: **4× slowdown**. Enable **Frames** and **Screenshots**.
2. Paste in the console before recording:

   ```js
   new PerformanceObserver(l => l.getEntries().forEach(e => e.duration > 100 && console.warn('long task', Math.round(e.duration)))).observe({ type: 'longtask', buffered: true });
   ```

3. Record while you play the hero, the mint demo, the calculator changes and the redeem demo.
4. Expect:
   - frames at 55 fps or more during each animation;
   - no "long task" warnings;
   - from navigation to the first chapter text painted in under 2 s, with the app already loaded.

## 5. Release checks

- `DigiDollarGuideMath.SamplePriceMicroUsd` and `dd.guide.sample.month` are set to the oracle price and month at release (research R8).
- The Spanish copy has been reviewed by a fluent speaker.
- `docs/PROCESS_FLOWS.md` has a "DigiDollar guide and in-context help" section.
