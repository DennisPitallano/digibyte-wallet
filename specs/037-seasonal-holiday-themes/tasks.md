# Tasks: Seasonal & Holiday Themes

**Input**: Design documents from `specs/037-seasonal-holiday-themes/`

**Prerequisites**: [plan.md](plan.md), [spec.md](spec.md), [research.md](research.md), [data-model.md](data-model.md), [contracts/season-runtime.md](contracts/season-runtime.md), [contracts/baku-image.md](contracts/baku-image.md), [contracts/seasonal-assets.md](contracts/seasonal-assets.md), [quickstart.md](quickstart.md)

**Tests**: Required for the pure logic (the plan's testing approach: written first, in xUnit). There is no bUnit or Playwright for wallet pages, so pages, CSS and art are checked with [quickstart.md](quickstart.md) in the browser preview (`digibyte-web`, port 5251) using the dev-only date override.

## Format: `[ID] [P?] [Story] Description`

- **[P]**: Can run in parallel with the tasks next to it (a different file, no dependency on an unfinished task)
- **[Story]**: The user story the task belongs to (US1 to US6, as numbered in spec.md)

## Path Conventions

- Web app: `src/DigiByte.Web/` (Services/Seasons, Components/Shared, Layout, Pages, wwwroot, Program.cs)
- Tests: `tests/DigiByte.Wallet.Tests/` (it already references DigiByte.Web; reuse `FakeStorageJs` from `BakuServiceTests.cs`)
- Run the feature's tests: `dotnet test tests/DigiByte.Wallet.Tests --filter "FullyQualifiedName~Season|FullyQualifiedName~BakuOutfit|FullyQualifiedName~MomentLedger|FullyQualifiedName~CountdownTips"`

## Rules that apply to every task

- **A test task is written before the task that makes it pass, and must fail before that task.** Where the member under test doesn't exist yet, the test project won't compile until the implementing task is done. That is expected, and it's the only time the build may be red.
- **The build and the suite are green after every implementation task.**
- **Season CSS never touches text.** Rules live only under `html[data-season="…"]`. They set only `--season-bg`, `--season-card-edge`, `--season-cta-glow` and `--season-nav-accent`, or style `.season-backdrop *`, `.season-moment *` and `.baku-image *`. They "MUST NOT change `color`, `font-*` or `opacity` on any text, input, QR or alert element" (contracts/season-runtime.md).
- **Every `@keyframes` is switched off** under `prefers-reduced-motion: reduce`, `[data-season-paused]`, `[data-season-calm]` and `[data-season-still]`.
- **Every new user-facing string** goes into both `wwwroot/locales/en.json` and `wwwroot/locales/es.json` in the same task.
- **Art is `.webp` only** (never `.svg`, which the service worker doesn't cache offline), served from the wallet origin, and kept within the size limits in contracts/seasonal-assets.md.
- **Commits** use Conventional Commits, for example `feat(theme): …`, on branch `feature/seasonal-holiday-themes`.

---

## Phase 1: Setup

**Purpose**: Branch, folders and the empty stylesheet.

- [X] T001 Create branch `feature/seasonal-holiday-themes` from `main`, and create the folders `src/DigiByte.Web/Services/Seasons/` and `src/DigiByte.Web/wwwroot/images/seasons/winter/`
- [X] T002 [P] Create `src/DigiByte.Web/wwwroot/css/seasons.css` with a header comment that quotes the CSS contract rules above, and an empty `@media (prefers-reduced-motion: reduce)` block. Link it in `src/DigiByte.Web/wwwroot/index.html` after `app.css`
- [X] T003 [P] Add empty `season.*` and `settings.seasonal*` groups to `src/DigiByte.Web/wwwroot/locales/en.json` and `src/DigiByte.Web/wwwroot/locales/es.json`, so later tasks only add keys

---

## Phase 2: Foundational (blocking prerequisites)

**Purpose**: The season calendar, the service that applies a season, the JS bridge, and runtime Baku messages. Every user story depends on these.

**⚠️ CRITICAL**: No user story work can begin until this phase is complete.

- [X] T004 [P] Write `tests/DigiByte.Wallet.Tests/SeasonCalendarTests.cs`. `Resolve` should return:
  - winter on 2026-12-01 and 2026-12-30, and newyear (not winter) on 2026-12-31;
  - newyear on 2027-01-01 and 2027-01-02, and null on 2027-01-03;
  - birthday on 2027-01-10 only;
  - lunar on 2027-02-06 to 2027-02-12, and valentine on 2027-02-12 (shorter span wins);
  - valentine on 2027-02-14, and null on 2027-02-15;
  - valentine on 2029-02-13 and 2029-02-14, and lunar on 2029-02-15;
  - halloween on 2026-10-25 and 2026-10-31, and null on 2026-11-01.

  Also test:
  - `Next(2026-11-15)` is winter starting 2026-12-01.
  - `DigiByteAge(2027-01-10)` is 13 (genesis 2014-01-10).
  - The Lunar New Year table has a 2027 entry of 2027-02-06 and covers every year 2027–2036.
  - A guard test fails when `today.Year + 2` is beyond the table's last year.
- [X] T005 [P] Create the records in `src/DigiByte.Web/Services/Seasons/Season.cs` per data-model.md:
  - `Season(Id, NameKey, Span, Order, Outfit, Drop)`, with Id one of "`winter`, `newyear`, `birthday`, `lunar`, `valentine`, `halloween`".
  - `BakuOutfit(FullPoses)`, with `BakuOutfit.Standard` = {greeting, idea, celebrating}, and `Season.FullImage(pose)`.
- [X] T006 Implement `src/DigiByte.Web/Services/Seasons/SeasonCalendar.cs` so T004 passes:
  - All six seasons with the spans in data-model.md. Spans that cross the new year are handled.
  - `Order` is "birthday 0, newyear 1, valentine 2, lunar 3, halloween 4, winter 5".
  - The Lunar New Year table for 2027–2036 is taken from research R12, after cross-checking each date against a published almanac (the Hong Kong Observatory calendar).
  - `Resolve(DateOnly)` picks the shortest span, then the lowest Order.
  - `Next(DateOnly)`.
  - `DigiByteAge(DateOnly)`.
  - Outfits are empty placeholders for now; their content comes in US3, US4 and US6.
- [X] T007 [P] Add `BakuCatalog.GuardPoses` = {`guard`, `protective`, `locked`, `error`} in `src/DigiByte.Web/Services/BakuCatalog.cs`
- [X] T008 [P] Extend `tests/DigiByte.Wallet.Tests/BakuServiceTests.cs`:
  - `Register(msg)` makes `Find`/`Current` see a runtime message.
  - A registered Tip never beats a requested Warning.
  - Re-registering the same id replaces its text.
  - Dismissing a registered id persists in `dgb-baku-dismissed`.
- [X] T009 Implement `BakuService.Register(BakuMessage)` in `src/DigiByte.Web/Services/BakuService.cs`, keeping runtime messages in an in-memory dictionary. `Current` resolves through the runtime messages before `BakuCatalog.Find`. Make T008 pass.
- [X] T010 [P] Write `tests/DigiByte.Wallet.Tests/SeasonalThemeServiceTests.cs` (fake JS via `FakeStorageJs`, plus a fake clock):
  - Default is enabled when `dgb-seasonal` is missing, `"garbage"` or the read throws.
  - `"off"` gives `Active == null` and `seasonManager.apply("")`.
  - On 2026-12-15, `apply("winter")` is called.
  - `SetEnabledAsync(false)` writes `"off"`, applies `""` and raises `OnChanged` once. `SetEnabledAsync(true)` re-applies winter.
  - `RefreshAsync` after the clock moves from 2026-12-30 to 2026-12-31 applies `newyear`, and doesn't raise `OnChanged` when nothing changed.
  - No method throws when the JS calls throw.
  - Turning seasons on or off never writes `dgb-theme` (FR-008: the user's appearance choice is untouched).
- [X] T011 Implement `src/DigiByte.Web/Services/Seasons/SeasonalThemeService.cs` per contracts/season-runtime.md, so T010 passes:
  - `Enabled`, `Active`, `Next`, `Now`, `IsGiftDay`, `OnChanged`, `InitializeAsync`, `SetEnabledAsync` and `RefreshAsync`, using an injectable clock.
  - The Debug-only override reads `?season-date=` and `dgb-season-date-override` (`#if DEBUG`, research R7).
  - It keeps `HomeNoteId` and `TryClaimMoment` stubs returning null and false, until US1, US4 and US5.
- [X] T012 Add `window.seasonManager` to `src/DigiByte.Web/wwwroot/js/theme.js` per contracts/season-runtime.md:
  - `apply(id)` sets or removes `data-season` and writes `dgb-season-last`.
  - `calm(on)` is reference-counted and sets `data-season-calm`.
  - `armMidnight(dotnetRef)` uses one `setTimeout` to the next local midnight, which calls `OnMidnight` and re-arms. It also handles `visibilitychange`: it toggles `data-season-paused` and calls `OnVisible`.
  - `reducedMotion()`.
  - At boot: re-apply `dgb-season-last` unless `dgb-seasonal` is `"off"`, and set `data-season-still` when `hardwareConcurrency <= 4 && deviceMemory <= 2`.
- [X] T013 Register `SeasonalThemeService` in `src/DigiByte.Web/Program.cs`. In `src/DigiByte.Web/Layout/MainLayout.razor`, call `InitializeAsync` on first render and wire `[JSInvokable] OnMidnight` and `OnVisible` to `RefreshAsync`.
- [X] T014 [P] Create `src/DigiByte.Web/Components/Shared/CalmScreen.razor`, which calls `seasonManager.calm(true)` on first render and `calm(false)` on dispose and renders nothing. Place it as FR-011 requires ("send or sign confirmation, and QR display or scan screens"), mounted only while that step or QR is on screen, so the rest of the page keeps the theme (SC-001):
  - Recovery phrase and keys: `Pages/BackupSeed.razor`, `Pages/ExportXpub.razor`.
  - Unlock: `Pages/Unlock.razor`, `Components/Shared/UnlockWalletSheet.razor`.
  - Send and sign confirmations: the confirmation step of `Pages/Send.razor`, `Pages/DigiDollarSend.razor` and `Pages/MultisigSend.razor`; the signing step of `Pages/MultisigSigningRoom.razor` and `Pages/PsbtSign.razor`.
  - QR scan: `Components/Shared/QrScannerModal.razor`.
  - QR display: while the QR code is shown on `Pages/Receive.razor`, `Pages/DigiDollarReceive.razor`, `Pages/Payments.razor` (request QR), `Pages/Pay.razor` and the empty-wallet QR on `Pages/Home.razor`.

**Checkpoint**: `data-season` follows the (faked) date, but nothing is drawn yet. The feature's tests are green.

---

## Phase 3: User Story 1 - The wallet feels festive in December (Priority: P1) 🎯 MVP · Drop 1

**Goal**: From 1 to 30 December: winter background, snowfall, string lights, a frosted balance-card edge, seasonal glow on primary buttons, and a dismissible greeting on Home. Light and dark variants. Money and security screens are untouched.

**Independent Test**: quickstart.md rows 1, 2, 9, 10, 11 and 16 with the date set to 2026-12-15.

- [X] T015 [P] [US1] In `src/DigiByte.Web/wwwroot/css/seasons.css`, define the four tokens under `html[data-season="winter"]` (light: a frosty daylight gradient) and `html.dark[data-season="winter"]` (deep winter night). Then apply them:
  - the page background on the shell container used in `Layout/MainLayout.razor`;
  - `--season-card-edge` as a `::before` strip on the top border of the balance card and the main content cards (never under text);
  - `--season-cta-glow` as `box-shadow` on primary Send, Receive and Request buttons;
  - `--season-nav-accent` on the active item in `Layout/NavMenu.razor`.

  Add any hook class those elements lack in `Pages/Home.razor` and `Layout/NavMenu.razor`.
- [X] T016 [P] [US1] Create the winter art per contracts/seasonal-assets.md: `src/DigiByte.Web/wwwroot/images/seasons/winter/particle.webp` (snowflake, "Up to 64 × 64. At most 4 KB"), and optionally `backdrop-light.webp` and `backdrop-dark.webp` ("Up to 1080 × 1920. At most 120 KB")
- [X] T017 [US1] Create `src/DigiByte.Web/Components/Shared/SeasonalBackdrop.razor`:
  - It renders nothing when `SeasonalThemeService.Active` is null. Otherwise it renders `<div class="season-backdrop" aria-hidden="true">` with up to 30 particle elements (spread out with a fixed pattern, so renders are identical) and, for winter, a string-lights strip.
  - It re-renders on `OnChanged`.
  - Add it to `Layout/MainLayout.razor` behind `<main>`.
- [X] T018 [US1] In `src/DigiByte.Web/wwwroot/css/seasons.css`, style `.season-backdrop` as fixed, `inset: 0`, `pointer-events: none`, `contain: strict`, behind content. Add the snowfall keyframes (only `transform` and `opacity`) and a slow lights twinkle. Stop all of them under the four pause conditions (reduced motion, paused, calm, still), with particles frozen in place as a still pattern.
- [X] T019 [US1] Add winter greeting strings to both locale files: `season.winter.name` ("Winter Holidays" / "Fiestas de invierno"), `season.winter.greeting.title` ("Happy holidays from Baku") and `season.winter.greeting.body`.
- [X] T020 [US1] Add `HomeNoteId` greeting logic to `tests/DigiByte.Wallet.Tests/SeasonalThemeServiceTests.cs`:
  - On 2026-12-05 with Baku Full, it returns `season.greeting.winter.2026`.
  - It's null when the greeting is dismissed, themes are off, Baku is GuardianOnly or Off, or no season is active.
  - The registered message is a `Tip` with pose `greeting` and localized title and body, and it's re-registered when the language changes.
- [X] T021 [US1] Implement the greeting in `src/DigiByte.Web/Services/Seasons/SeasonalThemeService.cs`: build and `Register` the `BakuMessage` "`season.greeting.{season}.{yyyy}`", severity `Tip`, from `LocalizationService`, and re-register on language change. Make T020 pass.
- [X] T022 [US1] In `src/DigiByte.Web/Pages/Home.razor`, on a funded Home, show `<BakuMessage MessageId="@Seasons.HomeNoteId">` in place of `home.tip` when `HomeNoteId` is not null. Keep `home.empty` for empty wallets (spec 025 FR-005).
- [ ] T023 [US1] Validate quickstart.md rows 1, 2, 9, 10, 11 and 16 in the browser preview. Fix any contrast failure by adjusting only the season tokens.
  - 2026-12-03: rows 1, 2, 9 (Unlock, Receive QR, QR scanner) and 11 (hidden state simulated) pass. Rows 10 (reduced motion) and 16 (offline) still need a device or devtools emulation the preview lacks.

**Checkpoint**: The winter look is live for anyone with the default setting. This is the MVP.

---

## Phase 4: User Story 2 - Users can turn seasonal themes on and off (Priority: P1) · Drop 1

**Goal**: A Seasonal themes switch in Settings → Appearance. On by default, instant, remembered, with a line showing the active or next season.

**Independent Test**: quickstart.md rows 3, 4 and 5.

- [X] T024 [P] [US2] Add strings to both locale files: `settings.seasonal`, `settings.seasonal.hint_active` ("{0} · until {1}"), `settings.seasonal.hint_next` ("No season right now · next: {0} on {1}") and `settings.seasonal.hint_off`. Also add `season.{id}.name` for newyear, birthday, lunar, valentine and halloween, because the "next season" line can name any of them.
- [X] T025 [US2] In `src/DigiByte.Web/Pages/Settings.razor`, under the Appearance block (after the light/dark/system segmented control, around line 346), add a switch row bound to `SeasonalThemeService.Enabled` that calls `SetEnabledAsync`. Add a hint line built from `Active` / `Next` with dates in the current culture. Subscribe to `OnChanged`.
- [X] T026 [US2] Validate quickstart.md rows 3, 4 and 5, including a reload and the switch working while a calm screen is open.

**Checkpoint**: Users can opt out. US1 and US2 together are shippable.

---

## Phase 5: User Story 3 - Baku dresses for the season (Priority: P1) · Drop 1

**Goal**: Friendly Baku poses wear the season's outfit (full costumed renders for greeting, idea and celebrating; the other poses stay everyday). Guard poses never do. Nothing is ever half-drawn.

**Independent Test**: quickstart.md rows 6, 7 and 8.

- [X] T027 [P] [US3] Write `tests/DigiByte.Wallet.Tests/BakuOutfitResolverTests.cs` per contracts/baku-image.md:
  - Each guard pose gives `Everyday` in every season.
  - greeting, idea and celebrating give `Full` for winter, with path `images/seasons/winter/baku-{pose}.webp`.
  - welcome, thinking, approve, open-arms, no-funds and support give `Everyday` for winter.
  - Themes off, no active season, or `forceEveryday` give `Everyday`.
  - An unknown pose gives `Everyday`.
  - A test asserts every season's `FullPoses` is exactly {greeting, idea, celebrating}, and that each of those images exists under `wwwroot/images/seasons/`.
- [X] T028 [US3] Implement `src/DigiByte.Web/Services/Seasons/BakuOutfitResolver.cs` and the `BakuLook` cases (`Everyday`, `Full`) with the four ordered rules in contracts/baku-image.md. Make T027 pass.
- [X] T029 [P] [US3] Create the winter Baku art per contracts/seasonal-assets.md: `images/seasons/winter/baku-greeting.webp`, `baku-idea.webp` and `baku-celebrating.webp`, re-rendered in costume (Gemini, from `tools/seasonal-art/PROMPTS.md`) and framed by `tools/seasonal-art/import_renders.py`: "The matching `images/mascot/poses/{pose}.webp` canvas, plus 20 % empty room on top for hats. At most 60 KB".
- [X] T030 [US3] Give every season `BakuOutfit.Standard` in `src/DigiByte.Web/Services/Seasons/SeasonCalendar.cs`.
- [X] T031 [US3] Create `src/DigiByte.Web/Components/Shared/BakuImage.razor` per contracts/baku-image.md:
  - Parameters `Pose`, `Class`, `ForceEveryday`, `Interactive` and `Lazy`.
  - An outer `<span class="baku-image" aria-hidden="true">`.
  - A `Full` image is bottom-aligned in the everyday box, with its 20 % top room overflowing upwards.
  - Any `onerror` in a Full look switches the component to `Everyday` permanently.
  - The same box size in every case.
  - It re-renders on `SeasonalThemeService.OnChanged`.
- [X] T032 [US3] Replace the raw `<img src="@BakuCatalog.PosePath(...)">` with `<BakuImage>` in:
  - `Components/Shared/BakuMessage.razor`: pass `ForceEveryday` when `Severity >= Warning`, and keep the existing image-failure fallback for the everyday image.
  - `Components/Shared/BakuWarningDialog.razor`: always `ForceEveryday`.
  - `Components/Shared/FirstReceiveCelebration.razor`
  - `Components/Shared/TxSuccessOverlay.razor`
  - `Components/Shared/SourceStatusCards.razor`
  - `Pages/Settings.razor` (line ~428)
- [X] T033 [P] [US3] Add `.baku-image` rules to `src/DigiByte.Web/wwwroot/css/seasons.css`: a relative box with the everyday aspect ratio and visible overflow, a bottom-aligned full image, and `object-fit: contain` matching the old `<img>` classes.
- [X] T034 [US3] Validate quickstart.md rows 6, 7 and 8 in the preview: the costumed images line up with the everyday poses, and hats aren't clipped by the screens' containers.

**Checkpoint**: Drop 1's Baku is in costume. US1, US2 and US3 are complete.

---

## Phase 6: User Story 5 - Baku's Holiday Security Countdown (Priority: P2) · Drop 1

**Goal**: One safety tip a day on Home from 13 to 24 December, with days remaining. Only when Baku is Full. Dismissible. Missed days are never shown later.

**Independent Test**: quickstart.md rows 13, 14 and 15.

> Done before US4 because it belongs to Drop 1 (due about 12 Dec), while US4 is Drop 2.

- [X] T035 [P] [US5] Write `tests/DigiByte.Wallet.Tests/CountdownTipsTests.cs`:
  - `For(2026-12-13)` is (1, 12), `For(2026-12-20)` is (8, 5) and `For(2026-12-24)` is (12, 1).
  - `For(2026-12-12)` and `For(2026-12-25)` are null.
  - The result for a date never depends on earlier dates (the "missed days" rule).
- [X] T036 [US5] Implement `src/DigiByte.Web/Services/Seasons/CountdownTips.cs` so T035 passes.
- [X] T037 [P] [US5] Add `season.countdown.title` ("{0} days to go"), `season.countdown.last` and `season.countdown.tip1` to `tip12` to both locale files, using the 12 English source tips in data-model.md and translating them to Spanish.
- [X] T038 [US5] Extend `tests/DigiByte.Wallet.Tests/SeasonalThemeServiceTests.cs`:
  - On 2026-12-13 to 2026-12-24, `HomeNoteId` returns `season.countdown.{yyyy-MM-dd}` in place of the greeting, with pose `idea`, severity `Tip` and a title containing the days left.
  - It's null when that day's tip is dismissed, when Baku isn't Full, or when themes are off.
  - On 2026-12-25 it falls back to the greeting rule.
- [X] T039 [US5] Implement the countdown in `SeasonalThemeService.HomeNoteId` and the message registration in `src/DigiByte.Web/Services/Seasons/SeasonalThemeService.cs`, so T038 passes. No Home change is needed beyond T022.
- [X] T040 [US5] Validate quickstart.md rows 13, 14 and 15 in the preview.

**Checkpoint**: Drop 1 is complete (US1, US2, US3 and US5). Release it by about 12 Dec (SC-010).

---

## Phase 7: User Story 4 - Holiday moments that surprise (Priority: P2) · Drop 2

**Goal**: Gift-wrapped receives on 24–25 Dec, New Year fireworks once a year, a DigiByte birthday banner and confetti on 10 Jan, and the snow-globe easter egg. Each moment is skippable, limited, and still under reduced motion.

**Independent Test**: quickstart.md rows 12 and 17–23.

- [X] T041 [P] [US4] Write `tests/DigiByte.Wallet.Tests/MomentLedgerTests.cs`:
  - `TryClaim("newyear:2027")` is true once, then false. The false result survives a simulated restart (re-created from the same `FakeStorageJs`).
  - Moving the clock back within 2027 doesn't make it claimable again.
  - On load in 2027, `newyear:2026` and `birthday:2026` are pruned.
  - Unparseable JSON is treated as empty.
  - When storage throws, claims work in memory for the session.
- [X] T042 [US4] Implement `src/DigiByte.Web/Services/Seasons/MomentLedger.cs` (`localStorage["dgb-season-moments"]`, a JSON map of key to ISO time). Wire `SeasonalThemeService.TryClaimMoment` to it. Make T041 pass.
- [X] T043 [P] [US4] Extend `tests/DigiByte.Wallet.Tests/SeasonalThemeServiceTests.cs`: `IsGiftDay` is true on 2026-12-24 and 2026-12-25 with themes on, and false on 2026-12-23, on 2026-12-26 and with themes off.
- [X] T044 [US4] Add an optional `ToastStyle` (`Default`, `Gift`) to `NotificationService.Success` in `src/DigiByte.Web/Services/NotificationService.cs`. Have `src/DigiByte.Web/Services/IncomingPaymentAnnouncer.cs` pass `Gift` when `SeasonalThemeService.IsGiftDay`, and not change the message text or the once-per-payment logic. Extend `tests/DigiByte.Wallet.Tests/IncomingPaymentAnnouncerTests.cs`: Gift style on 24 Dec, Default on 23 Dec, and the same message text in both.
- [X] T045 [US4] In `src/DigiByte.Web/Components/Shared/ToastContainer.razor` and `seasons.css`, render the `Gift` toast: a wrapped box that unwraps (about 1.2 s), then the same text. A tap skips to the text. Under reduced motion, the box is shown already open. Play `SoundService.PlayAsync` with the existing success sound (it plays only when sounds are on).
- [X] T046 [US4] Create `src/DigiByte.Web/Components/Shared/SeasonMomentHost.razor` and add it to `Layout/MainLayout.razor`:
  - It shows the fireworks moment when `TryClaimMoment("newyear:{yyyy}")` succeeds and either the midnight refresh crosses into 1 January while the page is visible, or the app is opened or made visible on 1 January (not 2 January).
  - About 3.5 s of CSS bursts with `season.newyear.title` ("Happy New Year from Baku"), with Baku as a celebrating `<BakuImage>`.
  - Tap or Escape ends it. Focus returns to where it was.
  - Under reduced motion, a still card that closes itself after 3 s.
  - The existing success sound plays if sounds are on.
- [X] T047 [US4] Create `src/DigiByte.Web/Components/Shared/SeasonalBanner.razor` and place it on `Pages/Home.razor`: on the birthday season it shows `season.birthday.banner` ("DigiByte turns {0} today", from `SeasonCalendar.DigiByteAge`) all day, with confetti only when `TryClaimMoment("birthday:{yyyy}")` succeeds, and no confetti under reduced motion.
- [X] T048 [P] [US4] Create the newyear and birthday art per contracts/seasonal-assets.md: in `images/seasons/newyear/` and `images/seasons/birthday/`, three full costumed renders each (gold party hat, vest and sparkler; party hat, vest and cupcake), made like T029.
- [X] T049 [P] [US4] Add `html[data-season="newyear"]` and `html[data-season="birthday"]` tokens (light and dark), the fireworks and confetti keyframes, and the gift-unwrap keyframes to `src/DigiByte.Web/wwwroot/css/seasons.css`, all honouring the four pause conditions.
- [X] T050 [US4] Snow globe: in `BakuImage.razor`, when `Interactive`, count taps. Five within 3 s, while the active season is `winter` and the 10 s cooldown has passed, add `baku-snowglobe` for 2.5 s (a frost sparkle under reduced motion). Add the swirl keyframes to `seasons.css`. Add an `Interactive` parameter to `Components/Shared/BakuMessage.razor` (default false) that is passed on to its `<BakuImage>`, then set `Interactive="true"` on the Baku messages in `Pages/Home.razor` and `Pages/Welcome.razor`.
- [X] T051 [US4] Add strings to both locale files: `season.newyear.title`, `season.birthday.banner`, and `season.newyear.greeting.*` and `season.birthday.greeting.*`.
- [ ] T052 [US4] Validate quickstart.md rows 12 and 17–23 in the preview, including the first-receive case (row 18) where spec 025's celebration must win.
  - 2026-12-03: rows 12, 20 and 21 pass in the preview; row 18 is covered by `TheFirstPayment_OnGiftDay_IsCelebrated_NotGiftWrapped`. Row 20 found that opening the app locked spent the fireworks on the lock screen; fixed in `SeasonMomentHost`. Rows 17 and 23 (a real payment), 19 (midnight rollover) and 22 (reduced motion) remain.

**Checkpoint**: Drop 2 is complete. Release it by about 22 Dec (SC-010).

---

## Phase 8: User Story 6 - Future seasons from a season calendar (Priority: P3) · January 2027

**Goal**: Lunar New Year, Valentine's and Halloween each get their look, outfit and signature animation. Calendar data and art only: no screen changes (FR-004).

**Independent Test**: quickstart.md row 24.

- [X] T053 [P] [US6] Create the art for `images/seasons/lunar/` (Tang jacket and cap), `images/seasons/valentine/` (heart vest and top hat) and `images/seasons/halloween/` (witch hat and cape) per contracts/seasonal-assets.md: three full costumed renders each, made like T029, plus the valentine and halloween particles (`tools/seasonal-art/make_particles.py`). "Total new art per season: at most 400 KB".
- [X] T054 [US6] Fill the lunar, valentine and halloween `BakuOutfit` entries and their placements in `src/DigiByte.Web/Services/Seasons/SeasonCalendar.cs`, and extend `tests/DigiByte.Wallet.Tests/BakuOutfitResolverTests.cs` to cover all six seasons' `FullPoses`.
- [X] T055 [P] [US6] Add tokens for the three seasons (light and dark) and their backdrop animations (swaying lanterns, floating hearts, small bats) to `src/DigiByte.Web/wwwroot/css/seasons.css`, with the four pause conditions.
- [X] T056 [P] [US6] Add `season.{lunar,valentine,halloween}.greeting.title` and `.body` to both locale files.
- [X] T057 [US6] Validate quickstart.md row 24, then rows 6–8 for each new season.

- [X] T063 [US6] Add Easter (computus, Good Friday to Easter Monday), Diwali (table 2026–2035, Dhanteras to Bhai Dooj) and Thanksgiving (fourth Thursday of November, Thursday to Sunday) to `src/DigiByte.Web/Services/Seasons/SeasonCalendar.cs` with `RuleSpan` in `Season.cs`, their scenery in `SeasonalBackdrop.razor` and `seasons.css`, strings in both locales, and tests in `SeasonCalendarTests.cs` (research R14, quickstart row 24a). Baku's costumed greeting, idea and celebrating poses were added from Gemini renders with `tools/seasonal-art/import_renders.py`.
- [X] T064 [US4] Seasonal greeting on the unlock page (`SeasonalThemeService.UnlockNoteId`), winter snow on `.pin-box`, a seasonal flourish after the receive chime (`SoundService.FlourishFor`, `sounds.js`), and the Halloween moon kept clear of `.sponsors-pill` (quickstart rows 24b, 24c).

- [X] T065 [US3] Costumed DigiByte logos: `tools/seasonal-art/import_logos.py` frames the renders into `images/seasons/{id}/logo.webp` (New Year: `logo-2027.webp`); `DigiLogo Seasonal="true"` wears them on Unlock, Welcome, About, the loading screen and Not Found (never in QR codes or amounts); `SeasonCalendar.LogoFor` with tests. Also fixes `BakuService.Request` dropping a seasonal note asked for before it was registered (the unlock greeting could go missing).

**Checkpoint**: All nine seasons are live. Release before Lunar New Year 2027 (6 Feb).

---

## Phase 9: Polish & Cross-Cutting Concerns

- [X] T058 [P] Add a "Seasonal themes" section to `docs/ARCHITECTURE.md` (UI layer): the calendar, the `data-season` attributes, calm screens, the Baku outfit rules and the storage keys.
- [X] T059 [P] Add `CHANGELOG.md` entries for Drop 1 and Drop 2 (and January) under the release each ships in.
- [ ] T060 Check performance on a mid-range phone, or with devtools set to 4× CPU throttling: scroll Home and Activity with snowfall running, and confirm no long frames come from `.season-backdrop` (SC-005). Lower the particle count in `SeasonalBackdrop.razor` if needed. For SC-004, time one testnet send and one receive-and-request flow with themes on and with themes off (same device, same date override). The number of steps must be identical and the time within ±5 %.
- [ ] T061 Check accessibility: run axe or the Lighthouse accessibility audit on Home, Send, Receive and Settings for every season, in light and dark (SC-003). Confirm `aria-hidden` on all decoration, and that keyboard focus is never trapped by a moment.
- [X] T062 Run the full test suite (`dotnet test tests/DigiByte.Wallet.Tests --filter "FullyQualifiedName!~LiveExplorerBenchmarks"`) and `dotnet build`, and run the whole of quickstart.md once more before each drop's release pull request.

---

## Dependencies & Execution Order

### Phase dependencies

- **Setup (Phase 1)**: no dependencies.
- **Foundational (Phase 2)**: depends on Setup. **Blocks every story.**
- **US1 (Phase 3)**: depends on Foundational.
- **US2 (Phase 4)**: depends on Foundational. It can run alongside US1, but its validation (T026) is more useful once US1 draws something.
- **US3 (Phase 5)**: depends on Foundational. It's independent of US1 and US2, apart from sharing `seasons.css` (T033 adds a separate block).
- **US5 (Phase 6)**: depends on Foundational and on T021 and T022 (Home's seasonal note slot from US1).
- **US4 (Phase 7)**: depends on Foundational. T046 and T050 use `<BakuImage>` from US3 (T031).
- **US6 (Phase 8)**: depends on US3 (outfit plumbing) and Foundational (calendar).
- **Polish (Phase 9)**: after the stories in each drop.

### Release mapping (SC-010)

| Drop | Phases | Target |
|---|---|---|
| Drop 1 | 1, 2, 3 (US1), 4 (US2), 5 (US3), 6 (US5), plus T058–T062 for these | about 12 Dec 2026 |
| Drop 2 | 7 (US4), plus T059–T062 | about 22 Dec 2026 |
| January | 8 (US6), plus T059–T062 | before 6 Feb 2027 |

### Within each story

Test task → implementation that makes it pass → CSS and art → page wiring → quickstart validation.

## Parallel Opportunities

- **Phase 1**: T002 and T003.
- **Phase 2**: T004, T005, T007, T008, T010 and T014 are different files. T006 waits for T004 and T005; T009 for T008; T011 for T010.
- **Art runs alongside code from day one**: T016, T029, T048 and T053 can be produced by whoever makes the art while the code tasks proceed. Fallbacks keep the app correct without the art.
- **After Foundational**: US1 (T015–T023), US2 (T024–T026) and US3 (T027–T034) can be worked on at the same time, because they touch different files, apart from separate blocks in `seasons.css` and the locale files.

### Parallel example: Drop 1 after Phase 2

```text
Developer A: T015 → T017 → T018 → T019 → T020 → T021 → T022 → T023   (US1 look and greeting)
Developer B: T027 → T028 → T030 → T031 → T032 → T033 → T034          (US3 Baku outfits)
Developer C: T024 → T025 → T026, then T035 → T036 → T037 → T038 → T039 → T040   (US2, then US5)
Art:         T016 and T029 in parallel with all of the above
```

### Parallel example: User Story 4

```text
T041 (ledger tests), T043 (gift-day tests), T048 (art) and T049 (CSS) together;
then T042 → T044 → T045, and T046, T047 and T050 in parallel (different components)
```

## Implementation Strategy

### MVP first

1. Phase 1 and Phase 2 (foundation, tests green).
2. Phase 3 (US1): the winter look. **Stop and validate** with quickstart rows 1, 2, 9, 10, 11 and 16. This alone makes the wallet festive.
3. Add US2 (opt out) before any public release, because a theme without an off switch shouldn't ship.

### Incremental delivery

1. Drop 1 (about 12 Dec): US1, US2, US3 and US5. The countdown begins on 13 Dec, so Drop 1 must be live by then.
2. Drop 2 (about 22 Dec): US4. The gift unwrap needs to be live by 24 Dec, and the fireworks by 31 Dec.
3. January: US6, before Lunar New Year on 6 Feb 2027.

Each drop is a separate release pull request from `main`, tagged after merging, as with earlier wallet releases.
