# Research: Seasonal & Holiday Themes

**Feature**: [spec.md](spec.md) | **Plan**: [plan.md](plan.md) | **Date**: 2026-12-02

The Technical Context has no open unknowns. Each section below records one design decision.

## R1. Where the season is decided

- **Decision**: In C#, by a pure `SeasonCalendar.Resolve(DateOnly localToday)`, called by `SeasonalThemeService`. The result is pushed to the page as `data-season` on `<html>`. `theme.js` stores the last applied id (`dgb-season-last`) and re-applies it at boot, before Blazor starts.
- **Rationale**: One source of truth that can be tested with xUnit. The boot re-apply avoids a flash of the plain look on every start, at the cost of at most one wrong frame on the first open after a season changes, which C# then corrects.
- **Alternatives considered**:
  - The calendar in JS: two copies to keep in step, and no xUnit tests.
  - Server-provided seasons: a backend dependency and a network call, which goes against Principle V and the spec's offline assumption.

## R2. Re-checking the date

- **Decision**: Re-resolve on start, on `visibilitychange` to visible, and from one `setTimeout` that fires at the next local midnight and then re-arms itself. The midnight timer also drives the New Year fireworks.
- **Rationale**: This covers the spec's edge cases (clock changes, travel, the app left open overnight) without polling.
- **Alternatives considered**: A 60-second interval, which is wasteful and still up to a minute late at midnight.

## R3. How the look is applied

- **Decision**: CSS custom properties and attribute selectors in a new `wwwroot/css/seasons.css`, for example `html[data-season="winter"]` and `html.dark[data-season="winter"]`. Season rules only touch a short list of tokens and decorative pseudo-elements:
  - `--season-bg` (page background),
  - `--season-card-edge` (a frosted edge drawn as a `::before` strip along the card's top border, never under text),
  - `--season-cta-glow` (`box-shadow` on primary buttons),
  - `--season-nav-accent`.
- **Rationale**: Switching becomes a single attribute change (under 1 s, SC-002), with no Blazor re-render of every page. It works with the existing `.dark` class, and Tailwind needs no rebuild, because hand-written CSS is already loaded alongside it.
- **Alternatives considered**:
  - Per-component `@if (season)` markup: touches every page and makes "off" fragile.
  - Tailwind variants: would need a custom plugin, and classes in every component.

## R4. The moving decoration layer

- **Decision**: One fixed `<div class="season-backdrop" aria-hidden="true">` behind `<main>`, with `pointer-events: none`, `contain: strict` and `z-index` below content. It holds at most 30 particles (snowflakes or hearts as small `.webp` sprites or CSS shapes) animated only through `transform` and `opacity`. String lights are a CSS-drawn strip with a slow twinkle.
  - It is paused by `html[data-season-paused]` (set while `document.hidden`) and `html[data-season-calm]` (a calm screen is mounted), both of which set `animation-play-state: paused` and fade the layer out.
  - Under `@media (prefers-reduced-motion: reduce)`, the particles are frozen in place as a still pattern.
  - On low-power devices (`navigator.hardwareConcurrency <= 4 && navigator.deviceMemory <= 2`), JS sets `data-season-still`, which has the same effect.
- **Rationale**: Compositor-only animation keeps scrolling smooth (SC-005). A single layer means nothing can overlap content (FR-010, FR-012).
- **Alternatives considered**:
  - A `<canvas>` particle system: more control, but it drains more battery, needs a JS loop, and pauses less easily.
  - Lottie or other animation libraries: a new third-party dependency to self-host and audit, for little gain.

## R5. Calm screens

- **Decision**: A `<CalmScreen/>` component that adds `data-season-calm` to `<html>` while mounted (reference-counted, so overlapping sheets work) and removes it on dispose. It is placed on every screen FR-011 names, and mounted only while that step or QR code is on screen: `BackupSeed` and `ExportXpub`; `Unlock` and `UnlockWalletSheet`; the confirmation steps of `Send`, `DigiDollarSend` and `MultisigSend`; the signing steps of `MultisigSigningRoom` and `PsbtSign`; `QrScannerModal`; and the QR display on `Receive`, `DigiDollarReceive`, `Payments`, `Pay` and an empty `Home`. The full list is in tasks.md T014. The static seasonal background stays (it's "outside the content area"), and only motion stops.
- **Rationale**: Each screen opts in explicitly, so there's no central list of routes that can drift out of date, and modals that aren't routes are covered.
- **Alternatives considered**: A route allow-list in `MainLayout`, which misses sheets and modals.

## R6. Baku outfits (full renders only, revised 2026-12-03)

- **Decision**: A new `<BakuImage Pose Size Class>` component, used by all six current `PosePath` call sites. It asks a pure `BakuOutfitResolver` for a `BakuLook`:
  - `Full(path)`: `images/seasons/{season}/baku-{pose}.webp`, for greeting, idea and celebrating.
  - `Everyday(path)`: every guard pose (`guard`, `protective`, `locked`, `error`), every pose without a costumed render, and every case when seasons are off or Baku is Off.
  - If any image's `onerror` fires, the component drops to `Everyday` for that render. `BakuWarningDialog` always passes `ForceEveryday`.
- **Rationale**: Baku is a glossy 3D render. Accessories made separately and laid on top (tried first: flat drawings, then a small ray-marched 3D set) still read as stickers. Re-rendering the whole character in costume with an image model, from his everyday pose as reference, matches his look. Keeping guard poses everyday is a single rule, tested once.
- **Alternatives considered**: Hybrid overlays (the 2026-12-02 clarification): dropped because they looked pasted on. Costuming all nine friendly poses up front: 54 renders instead of 18; the other six can be added later through the same prompts and import script.

## R7. Testing dates in the browser

- **Decision**: In Development builds only, `SeasonalThemeService` reads a `?season-date=2026-12-24T23:59:50` query value (or the `dgb-season-date-override` localStorage key) as "now". Release builds ignore it (`#if DEBUG`).
- **Rationale**: The quickstart can walk through every season and moment without changing the computer's clock. Users can't trigger moments early.
- **Alternatives considered**: Changing the OS clock, which is slow and breaks TLS and explorer calls.

## R8. Moment limits

- **Decision**: `MomentLedger` keeps `{ key: ISO time played }` in `dgb-season-moments`:
  - `newyear:{year}` and `birthday:{year}`: once per year.
  - `snowglobe` is not ledgered: it's user-triggered, with a 10 s cooldown in memory.
  - Gift unwraps rely on the announcer's existing once-per-payment rule, so they aren't ledgered.

  Keys from earlier years are pruned on load. If storage is blocked, the ledger lives in memory for the session.
- **Rationale**: Keys based on the year make a clock change or travel within a year harmless (SC-006). Pruning keeps the stored value tiny.

## R9. New Year fireworks trigger

- **Decision**: Fireworks play when `newyear:{Y}` is unplayed, themes are on, motion is allowed, and either:
  - the midnight timer fires as the local date becomes 1 January Y while the app is visible, or
  - the app is opened or made visible on 1 January Y.

  They don't play on 2 January. The show is about 3.5 s of CSS bursts. Tapping it or pressing Escape ends it. Under reduced motion it's a still "Happy New Year" card that closes itself after 3 s.

## R10. Gift-wrapped receives

- **Decision**: `NotificationService.Success(message, ToastStyle style = Default)`. `IncomingPaymentAnnouncer` passes `ToastStyle.Gift` when the active season is Winter Holidays, the date is 24 or 25 December, and themes are on. `ToastContainer` draws a gift box that unwraps (about 1.2 s; tap to skip) and then shows the same `message` text as usual. The first-receive celebration (spec 025) is unchanged and wins, because it already replaces the toast for a first payment.
- **Rationale**: The text and once-per-payment logic stay in one place (the announcer, commit 4292241), and the gift is only a different presentation.

## R11. Seasonal Baku notes and localization

- **Finding**: `BakuCatalog` messages are English-only literals, but FR-024 requires English and Spanish seasonal text.
- **Decision**: `BakuService.Register(BakuMessage)` adds runtime messages that `Find` falls back to. `SeasonalThemeService` builds them with `LocalizationService` text, under ids such as `season.greeting.winter.2026` and `season.countdown.2026-12-13`, and re-registers them when the language changes.
  - Home requests the seasonal id in place of `home.tip`, and only on a funded Home: `home.empty` keeps priority (spec 025, FR-005).
  - Severity is always `Tip`, so any Warning or Critical message wins (FR-017).
  - Dismissal uses the existing `dgb-baku-dismissed` list. Ids carry the year or date, so next year's greeting shows again.
  - Countdown notes show only when `BakuService.Mode == Full`. The greeting also needs Baku at Full, because a Baku note with Baku Off makes no sense.
- **Alternatives considered**: Localizing the whole `BakuCatalog`. That's worthwhile, but it's a separate change and out of scope.

## R12. Lunar New Year dates

- **Decision**: A table in `SeasonCalendar` of the first day of Lunar New Year for 2027–2036: 2027-02-06, 2028-01-26, 2029-02-13, 2030-02-03, 2031-01-23, 2032-02-11, 2033-01-31, 2034-02-19, 2035-02-08, 2036-01-28. The season runs from that day for 15 days, to the Lantern Festival (lengthened from 7 days on 2026-12-03). For years after the table, the season is skipped, and a test fails once the table has fewer than 2 years left, as a reminder to extend it.
- **Note**: Cross-check the table against a published almanac (for example, the Hong Kong Observatory calendar) when implementing, and pin it with a test.

## R13. Overlaps

- **Decision**: When seasons overlap, the shortest span wins, then a fixed order (Birthday > New Year > Valentine's > Lunar New Year > Halloween > Winter Holidays > Easter > Diwali > Thanksgiving). Diwali (5 days) wins inside Halloween when it falls in October (2027, 2028, 2030, 2033, 2035), and Thanksgiving (4 days) wins 1 December over winter in years its Sunday reaches it (2030). In practice: Valentine's (12–14 Feb) wins over Lunar New Year in 2029 (13–19 Feb) on 13–14 Feb, and Lunar New Year resumes on the 15th.

## R14. Sounds

- **Decision**: No new audio files. The fireworks and the gift unwrap call `SoundService.PlayAsync` with the existing success sound, which plays only when sounds are on (FR-027).
- **Rationale**: This keeps the asset budget small. A seasonal chime can be added later without any change to the design.

## R15. Art production

- **Decision**: Use the same pipeline as the existing poses (generated, then cut with `tools/mascot-slice/slice.py`), exported to `.webp`. The service worker already caches `.webp` for offline use. Avoid `.svg`: the offline include list in `service-worker.published.js` doesn't cover it. Each full costumed pose must keep the everyday pose's canvas size and the position of Baku's body within it, so `<BakuImage>` can swap images without any layout shift. File names and sizes are in [contracts/seasonal-assets.md](contracts/seasonal-assets.md).
- **Risk**: Art is the critical path for Drop 1. The fallback rules mean the code can ship first with no images or only some of them.

## R14. Easter, Diwali and Thanksgiving dates (added 2026-12-03)

- **Decision**: Easter is computed with the anonymous Gregorian computus (valid for every Gregorian year) and runs Good Friday to Easter Monday. US Thanksgiving is the fourth Thursday of November and runs Thursday to Sunday. Diwali's main day (Lakshmi Puja) follows the lunisolar calendar and has no simple rule, so it is a table for 2026–2035 from Drik Panchang, cross-checked against other published panchangs: 2026-11-08, 2027-10-29, 2028-10-17, 2029-11-05, 2030-10-26, 2031-11-14, 2032-11-02, 2033-10-22, 2034-11-10, 2035-10-30. The season runs from two days before (Dhanteras) to two days after (Bhai Dooj). As with Lunar New Year, a test fails once fewer than two years are left.
- **Rationale**: Rules where a rule exists (no maintenance), a table only where one is unavoidable.
- **Alternatives considered**: A Diwali approximation from new-moon dates: rejected, as regional panchangs differ by a day and a wrong date is worse than a table.

