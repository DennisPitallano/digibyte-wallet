# Implementation Plan: Seasonal & Holiday Themes

**Branch**: `feature/seasonal-holiday-themes` (spec directory `037-seasonal-holiday-themes`) | **Date**: 2026-12-02 | **Spec**: [spec.md](spec.md)

**Input**: Feature specification from `/specs/037-seasonal-holiday-themes/spec.md`

## Summary

The wallet dresses up for the season, decided entirely on the device from the local date. Seasonal themes have one on/off switch (default on). The work lands in two drops for December 2026, and the remaining seasons follow in January 2027.

1. **A pure season calendar.**
   - `SeasonCalendar` holds the nine seasons: Winter Holidays, New Year, DigiByte Birthday, Lunar New Year (from a table of dates for 2027–2036), Valentine's, Easter (computed), Halloween, Diwali (from a table of dates for 2026–2035) and Thanksgiving (fourth Thursday of November).
   - `Resolve(DateOnly)` returns the active season. When seasons overlap, the shorter one wins, then a fixed order.
   - No server and no network: the calendar ships in the app.
2. **One service that applies the season.**
   - `SeasonalThemeService` holds the on/off choice (`localStorage` key `dgb-seasonal`) and the active season.
   - It sets `data-season="<id>"` on `<html>` through a small extension of `theme.js`.
   - It re-checks the date when the app starts, when it becomes visible again, and at local midnight.
   - `theme.js` re-applies the last season it saw before Blazor starts, so the page doesn't flash. C# corrects it a moment later if the date has moved on.
3. **Look and decoration in CSS.**
   - A new self-hosted `wwwroot/css/seasons.css` overrides a few design tokens per season and for light and dark: the page background, the balance-card edge, the primary button accent and the nav accent.
   - A `<SeasonalBackdrop>` in `MainLayout` draws the moving layer (snow, string lights; hearts and lanterns later) behind the content. It has `pointer-events: none` and `aria-hidden`, and moves only with `transform` and `opacity`, with at most 30 particles.
   - The layer stops in three cases: under `prefers-reduced-motion` (still version), while the page is hidden (`animation-play-state`), and on calm screens.
   - Every calm screen in FR-011 mounts a `<CalmScreen/>` marker, which sets `data-season-calm` while that step or QR code is shown: recovery phrase and xpub export, the quick-unlock sheet, send and sign confirmations (DGB, DigiDollar, multisig, PSBT), the QR scanner, and QR display on Receive, DigiDollar Receive, Request, Pay and an empty Home. T014 holds the full list.
4. **Baku in costume.**
   - A new `<BakuImage>` replaces the six raw `<img src=PosePath>` call sites.
   - A pure `BakuOutfitResolver` decides, for a pose and season, between a full costumed render (greeting, idea and celebrating) and the everyday pose.
   - Guard, protective, locked and error poses are never costumed.
   - If the costumed image fails to load, Baku falls back to the plain everyday pose.
   - The snow-globe easter egg (5 taps within 3 s) lives here too.
5. **Holiday moments with a ledger.**
   - A `MomentLedger` (`localStorage` key `dgb-season-moments`) records each one-off moment by key, for example `newyear:2027` or `birthday:2027`, so it plays no more than its limit.
   - A `<SeasonMomentHost>` in `MainLayout` runs the New Year fireworks. They run at local midnight on 31 December, or on the first open on 1 January if it was missed.
   - Home shows the birthday banner.
   - The existing `IncomingPaymentAnnouncer` toast gets a `Gift` style on 24–25 December. The text is unchanged; it only arrives wrapped.
6. **Seasonal Baku notes.**
   - The greeting and the 12-day Holiday Security Countdown are localized Baku messages (English and Spanish) that are registered at runtime with `BakuService`.
   - They go through its existing rule of one message per screen, take the place of `home.tip` on a funded Home, give way to `home.empty` and to every Warning or Critical message, and are dismissed through the existing dismissed list.
7. **Settings.** Settings → Appearance gets a "Seasonal themes" switch, with a line underneath showing the active season or the next one.

There is no server change, no new network destination, no new package, no CSP change and no change to `DigiByte.Crypto` or `DigiByte.Wallet`. New art (Baku outfits and backdrop images) is `.webp`, which the service worker already caches for offline use.

**Drops (spec SC-010)**:
- **Drop 1, by about 12 Dec:** steps 1–4, the greeting and countdown from step 6, and step 7, for the Winter Holidays season only.
- **Drop 2, by about 22 Dec:** step 5, with the New Year and Birthday seasons' look.
- **January 2027:** Lunar New Year, Valentine's and Halloween, which are calendar entries plus art and CSS only.

## Technical Context

**Language/Version**: C# / .NET 10, Blazor WebAssembly (PWA); a little JavaScript in `wwwroot/js`; CSS (Tailwind plus hand-written `app.css`)

**Primary Dependencies**: Existing only. No animation library: CSS keyframes, plus a few lines of JS for the visibility pause and the midnight timer.

**Storage**: Two new `localStorage` keys, `dgb-seasonal` (`"on"` or `"off"`; missing means on) and `dgb-season-moments` (JSON map of moment key to the time it played). Also `dgb-season-last`, the last applied season id, which `theme.js` uses only to avoid the flash at boot. Seasonal notes use the existing `dgb-baku-dismissed`. No `ISecureStorage`, nothing secret, nothing leaves the device. See [data-model.md](data-model.md).

**Testing**:
- xUnit in `tests/DigiByte.Wallet.Tests` (it already references `DigiByte.Web` and has `FakeStorageJs`), written first, for the pure classes: `SeasonCalendar`, `BakuOutfitResolver`, `MomentLedger`, `CountdownTips` and `SeasonalThemeService` (toggle, persistence, re-resolve).
- There is no bUnit or Playwright for wallet pages, so pages and CSS are checked in the browser preview with [quickstart.md](quickstart.md), using a date override that only works in development (see research R7).

**Target Platform**: Installed PWA, and mobile and desktop browsers. Everything works offline.

**Project Type**: Web app (Blazor WASM). All changes are in `src/DigiByte.Web`.

**Performance Goals**:
- No visible scroll stutter on a mid-range phone (SC-005). The decoration layer uses at most 30 particles, animates only `transform` and `opacity`, and sits on its own compositing layer with `contain: strict`.
- The on/off switch takes effect within 1 s (SC-002). It is one attribute change, applied synchronously.
- No extra work when no season is active: the backdrop renders nothing.

**Constraints**:
- No decoration over balances, amounts, addresses, QR codes, forms or warnings (FR-010): the backdrop sits beneath all content and cards stay opaque.
- WCAG 2.1 AA contrast in every season, in both light and dark.
- Reduced motion is respected everywhere.
- Every asset is self-hosted, so the CSP stays as it is.
- On devices with 4 or fewer CPU cores and 2 GB of memory or less (`navigator.deviceMemory` ≤ 2), the theme uses its still version. Safari and Firefox don't expose `deviceMemory`, so there the full animation runs unless the device asks for reduced motion; T060's 4× CPU throttle check is the performance bar (SC-005).

**Scale/Scope**:
- 9 seasons and 5 moment types.
- About 6 Baku call sites, about 12 screens dressed through shared tokens, and about 14 calm-screen placements (T014).
- About 40 new locale keys, each in `en.json` and `es.json`.
- Art per season: 3 full costumed renders (made with an image model, framed by `tools/seasonal-art/import_renders.py`), an optional particle and 1–2 optional backdrop images.

## Constitution Check

*GATE: Must pass before Phase 0 research. Re-check after Phase 1 design.*

| Principle / rule | Applies? | Status |
|---|---|---|
| I. Self-custody | Doesn't touch keys or seed. The seed-reveal screen is made calmer (no motion). | ✅ Pass |
| II. In-browser cryptography | No crypto and no server role. | ✅ Pass |
| III. Test-first for Crypto & Wallet | No changes to `DigiByte.Crypto` or `DigiByte.Wallet`. The new pure logic is still tested first, following the project's practice (as in spec 036). | ✅ Pass |
| IV. Boundary discipline | Everything stays in `DigiByte.Web`, which owns presentation. Season dates are a presentation concern, so they don't belong in a lower layer. | ✅ Pass |
| V. Resilience and graceful degradation | No backend dependency at all. If art fails to load, the everyday look is shown. If storage is blocked, the defaults apply (themes on, moments treated as unplayed for that session only). | ✅ Pass |
| CSP: self-hosted assets | New `.webp` and `.css` files are served from the wallet origin. No CDN and no CSP edit. | ✅ Pass |
| Secret hygiene | The new storage keys hold only preferences and moment times. | ✅ Pass |
| Conventional commits / branching | `feature/seasonal-holiday-themes`, with `feat(theme): …` commits. | ✅ Pass |
| Documentation | Add a "Seasonal themes" note to `docs/ARCHITECTURE.md` (UI layer) and entries in `CHANGELOG.md` for each drop. | ✅ Planned |

**Post-design re-check (after Phase 1)**: still all pass. The contracts add no network calls, and the only new persistent data is the three `localStorage` keys above.

## Project Structure

### Documentation (this feature)

```text
specs/037-seasonal-holiday-themes/
├── plan.md              # This file
├── research.md          # Phase 0 decisions
├── data-model.md        # Season, BakuOutfit, HolidayMoment, preferences, ledger
├── quickstart.md        # Browser validation per drop
├── contracts/
│   ├── season-runtime.md   # SeasonalThemeService API, <html> attributes, JS interop, storage keys
│   ├── baku-image.md       # <BakuImage> component and outfit resolution rules
│   └── seasonal-assets.md  # Art file layout, naming, sizes and framing
└── tasks.md             # Phase 2 (/speckit-tasks, not created here)
```

### Source Code (repository root)

```text
src/DigiByte.Web/
├── Services/Seasons/
│   ├── SeasonCalendar.cs          # NEW: pure; seasons, Lunar New Year table, Resolve(), Next()
│   ├── Season.cs                  # NEW: records for Season, SeasonSpan, BakuOutfit
│   ├── BakuOutfitResolver.cs      # NEW: pure; (pose, season) → full / everyday
│   ├── MomentLedger.cs            # NEW: once-per-payment/day/year rules over a key→time map
│   ├── CountdownTips.cs           # NEW: pure; date → tip index and days left (13–24 Dec)
│   └── SeasonalThemeService.cs    # NEW: on/off, active season, re-resolve, JS apply, Baku note registration
├── Services/BakuService.cs        # CHANGE: Register(BakuMessage) for runtime messages; Find falls back to them
├── Services/BakuCatalog.cs        # CHANGE: GuardPoses set; PosePath unchanged
├── Services/IncomingPaymentAnnouncer.cs   # CHANGE: passes ToastStyle.Gift on 24–25 Dec when themes are on
├── Services/NotificationService.cs        # CHANGE: optional ToastStyle on Success
├── Components/Shared/
│   ├── BakuImage.razor            # NEW: costumed, overlaid or everyday pose, with fallback and snow-globe taps
│   ├── SeasonalBackdrop.razor     # NEW: moving decoration layer
│   ├── SeasonMomentHost.razor     # NEW: fireworks overlay (Drop 2)
│   ├── SeasonalBanner.razor       # NEW: DigiByte birthday banner on Home (Drop 2)
│   ├── CalmScreen.razor           # NEW: marker that sets data-season-calm while mounted
│   ├── ToastContainer.razor       # CHANGE: Gift style (wrapped → unwrap → same text)
│   ├── BakuMessage.razor, BakuWarningDialog.razor, FirstReceiveCelebration.razor,
│   │   TxSuccessOverlay.razor, SourceStatusCards.razor   # CHANGE: <img> → <BakuImage>
├── Layout/MainLayout.razor        # CHANGE: <SeasonalBackdrop/>, <SeasonMomentHost/>
├── Pages/Home.razor               # CHANGE: seasonal note in place of home.tip; banner
├── Pages/Settings.razor           # CHANGE: Seasonal themes switch and status line
├── Pages/BackupSeed.razor, ExportXpub.razor, Unlock.razor,
│   Send.razor, DigiDollarSend.razor, MultisigSend.razor (confirm steps),
│   MultisigSigningRoom.razor, PsbtSign.razor (signing steps),
│   Receive.razor, DigiDollarReceive.razor, Payments.razor, Pay.razor, Home.razor (QR shown),
│   Components/Shared/UnlockWalletSheet.razor, QrScannerModal.razor   # CHANGE: <CalmScreen/> (T014)
├── Program.cs                     # CHANGE: register SeasonalThemeService
├── wwwroot/css/seasons.css        # NEW: per-season tokens (light/dark), backdrop, moments, reduced motion
├── wwwroot/js/theme.js            # CHANGE: seasonManager (apply, pause on hidden, midnight timer, low-power check)
├── wwwroot/index.html             # CHANGE: <link> seasons.css
├── wwwroot/images/seasons/<season>/…  # NEW: art (see contracts/seasonal-assets.md)
└── wwwroot/locales/en.json, es.json   # CHANGE: season.* keys

tests/DigiByte.Wallet.Tests/
├── SeasonCalendarTests.cs         # NEW
├── BakuOutfitResolverTests.cs     # NEW
├── MomentLedgerTests.cs           # NEW
├── CountdownTipsTests.cs          # NEW
└── SeasonalThemeServiceTests.cs   # NEW (uses existing FakeStorageJs)
```

**Structure Decision**: Everything is in the existing `DigiByte.Web` project, with tests in the existing `DigiByte.Wallet.Tests` (which already references Web, as the Baku and announcer tests do). The new code goes in a `Services/Seasons/` folder so the feature stays together and is easy to find.

## Complexity Tracking

No constitution violations to justify.
