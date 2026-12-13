# Tasks: Vault Tier Disclaimer (Bronze, Silver, Gold, Obsidian)

**Input**: Design documents from `/specs/041-vault-tier-disclaimer/`

**Prerequisites**: [plan.md](plan.md), [spec.md](spec.md), [research.md](research.md), [data-model.md](data-model.md), [contracts/](contracts/), [quickstart.md](quickstart.md)

**Tests**: included. The plan's Testing section and the constitution's merge gate (`dotnet build` + `dotnet test`) call for unit tests on the new logic: the looks table, the guide address and the Help text. UI is checked by hand with [quickstart.md](quickstart.md).

**Organization**: tasks are grouped by user story, so each story can be built and checked on its own.

## Format: `[ID] [P?] [Story] Description`

- **[P]**: can run in parallel (different files, no dependency on an unfinished task)
- **[Story]**: US1 = Mint screen and vault detail, US2 = guide, US3 = Help

## Path Conventions

- App: `src/DigiByte.Web/` (Blazor WASM). Tests: `tests/DigiByte.Wallet.Tests/` (already references `DigiByte.Web`).
- Locales: `src/DigiByte.Web/wwwroot/locales/en.json` and `es.json`. Every key added to one MUST be added to the other (`LocaleFilesTests` enforces parity and matching `{n}` placeholders).
- Wording rules for every new string (FR-012):
  - never rank a look ("better", "premium", "rare");
  - never use the word "tier" for the looks, except the one quoted use in `help.digidollar.7.q` (research R6).
- Spanish metal names are the badges' own: Bronce, Plata, Oro, Obsidiana.

---

## Phase 1: Setup (Shared Infrastructure)

**Purpose**: confirm a green baseline before changing anything.

- [X] T001 Run `dotnet build src/DigiByte.Web` and `dotnet test tests/DigiByte.Wallet.Tests` from the repo root and record that both pass on the current branch `feat/vault-tier-disclaimer` (no file changes)

---

## Phase 2: Foundational (Blocking Prerequisites)

**Purpose**: the single source for the look amounts, the guide address for the looks section, and the shared sheet text. US1, US2 and US3 all read these.

**⚠️ CRITICAL**: no user story work can begin until this phase is complete.

- [X] T002 [P] Add failing tests in `tests/DigiByte.Wallet.Tests/DigiDollarMint/VaultTextTests.cs`:
  - `DdVaultText.Looks` has exactly 4 entries in ascending start order: Bronze 0, Silver 50_000, Gold 100_000, Obsidian 250_000 cents.
  - The first entry starts at 0.
  - `DdVaultText.Tier` maps 49_999 → Bronze, 50_000 → Silver, 99_999 → Silver, 100_000 → Gold, 249_999 → Gold, 250_000 → Obsidian, 0 → Bronze and -1 → Bronze.
  - For every entry `e`, `Tier(e.StartCents) == e.Tier`.
  - `DdVaultText.LookAmount(cents, culture)` formats whole dollars with the culture's group separator:
    `LookAmount(250_000, en-US)` == "$2,500", `LookAmount(50_000, en-US)` == "$500", and `LookAmount(250_000, es-ES)`
    uses es-ES grouping (assert against `(2500m).ToString("N0", es-ES)` with the "$" prefix, not a hard-coded string).
- [X] T003 [P] Add failing tests in `tests/DigiByte.Wallet.Tests/DigiDollarGuide/GuideRoutesTests.cs`:
  - `DigiDollarGuideRoutes.StepsOf(GuideChapter.Vault)` is exactly `["looks"]`.
  - `Parse("?ch=vault&step=looks")` gives chapter Vault, step "looks".
  - `Parse("?ch=vault&step=other")` gives chapter Vault, step null.
  - `ForVaultLooks(null)` == `"/help/digidollar?ch=vault&step=looks"`.
  - `ForVaultLooks("/digidollar/mint?step=amount")` round-trips through `Parse` with `ReturnPath` == `/digidollar/mint?step=amount`.
  - `ForVaultLooks("https://evil.example")` has no `from=`.
- [X] T004 In `src/DigiByte.Web/Services/DdVaultText.cs`:
  - Add `public sealed record DdVaultLook(DdVaultTier Tier, long StartCents);`.
  - Add `public static IReadOnlyList<DdVaultLook> Looks` = [Bronze 0, Silver 50_000, Gold 100_000, Obsidian 250_000].
  - Rewrite `Tier(long principalCents)` to return the last entry whose `StartCents <= Math.Max(0, principalCents)`, replacing the `switch`.
  - Keep the XML summary, updated to say the table is the single source for the badge and every explanation (FR-009).
  - Makes T002 pass.
- [X] T005 In `src/DigiByte.Web/Services/DigiDollarGuideRoutes.cs`:
  - Add `private static readonly string[] VaultSteps = ["looks"];` and return it from `StepsOf` for `GuideChapter.Vault`.
  - Add `public static string ForVaultLooks(string? from) => For(GuideChapter.Vault, "looks", from);` with an XML summary naming spec 041 FR-006.
  - Makes T003 pass.
- [X] T006 Add the shared look keys to both `src/DigiByte.Web/wwwroot/locales/en.json` and `es.json`, with the English values exactly as in [data-model.md](data-model.md):
  - `dd.look.note` (English verbatim: "The vault's look follows the amount. Every vault has the same rules, fee and protection.")
  - `dd.look.more`, `dd.look.moreLabel`
  - `dd.look.sheet.title`, `dd.look.sheet.lead`
  - `dd.look.row.bronze` (placeholder `{0}`), `dd.look.row.from` (placeholder `{0}`)
  - `dd.look.fact.lock`, `dd.look.fact.terms`, `dd.look.fact.chain`, `dd.look.fact.perks`
  - `dd.look.sheet.guide`, `dd.look.sheet.close`

  Spanish values are faithful translations, for example `dd.look.note`: "El aspecto de la bóveda depende del importe. Todas las bóvedas tienen las mismas reglas, comisión y protección."
- [X] T007 Add a whole-dollar formatter for look amounts, `public static string LookAmount(long cents, CultureInfo culture)`, in `src/DigiByte.Web/Services/DdVaultText.cs`. It returns e.g. "$500", "$1,000" and "$2,500" with no decimals, using `culture`'s group separator. Makes the `LookAmount` tests from T002 pass.

**Checkpoint**: `dotnet test tests/DigiByte.Wallet.Tests` passes; the badge on the Mint screen looks exactly as before.

---

## Phase 3: User Story 1 - Understand the vault look while minting (Priority: P1) 🎯 MVP

**Goal**: the Mint Amount step shows the fixed note under the badge with a More button that opens the looks sheet. The vault detail screen gets an info button that opens the same sheet (FR-001, FR-002, FR-003, FR-011, FR-014).

**Independent Test**: quickstart steps 1–5, 9 and 10. With $1,000 entered, the Amount step alone answers "Does a Gold vault get anything a Bronze vault doesn't?" with "No".

### Implementation for User Story 1

- [X] T008 [P] [US1] Create `src/DigiByte.Web/Components/DigiDollar/DdVaultLooksSheet.razor`, a bottom sheet modelled on `src/DigiByte.Web/Components/DigiDollar/LabsSheet.razor`. Per [contracts/ui-vault-look-note.md](contracts/ui-vault-look-note.md):
  - **Parameters**: `IsOpen` (bool), `OnClose` (EventCallback) and `From` (string?, the return path).
  - **Dialog**: an overlay that closes on tap; `role="dialog"`, `aria-modal="true"`, `aria-labelledby="dd-looks-title"`; a close button with `aria-label` `dd.look.sheet.close`; Escape closes it.
  - **Content, in order**:
    1. Title `dd.look.sheet.title` (`id="dd-looks-title"`, `tabindex="-1"`, focused on open with `ElementReference.FocusAsync()`).
    2. Lead `dd.look.sheet.lead`.
    3. A list of 4 rows from `DdVaultText.Looks`. Each row has a `DdVaultDoor` with `Size="36"`, `Tier` set to that look, `State="VaultState.Open"` and `Label=""`, wrapped `aria-hidden="true"`; then `DdVaultText.MetalName(L, look.Tier)`; then the range. Bronze uses `L.T("dd.look.row.bronze", LookAmount(Looks[1].StartCents))`; the others use `L.T("dd.look.row.from", LookAmount(look.StartCents))`, with the culture from `DigiDollarFormat.CultureFor(L.CurrentLocale)`.
    4. A list of the 4 facts `dd.look.fact.lock`, `.terms`, `.chain` and `.perks`.
    5. A link `<a href="@DigiDollarGuideRoutes.ForVaultLooks(From)">` with the text `dd.look.sheet.guide`.
  - Opening and closing changes nothing else on the page.
  - Every way of closing (✕, Escape, tap outside) only invokes `OnClose`. The sheet does not move focus on close; the component that owns the opening button does (T009, T011).
- [X] T009 [P] [US1] Create `src/DigiByte.Web/Components/DigiDollar/DdVaultLookNote.razor`:
  - A `<p id="dd-look-note" class="text-xs text-slate-500 dark:text-slate-400">` with the text `L.T("dd.look.note")`, followed by a `<button type="button" class="dd-look-more">` showing `dd.look.more`, with `aria-label` `dd.look.moreLabel`.
  - The button toggles a private `open` flag that renders `<DdVaultLooksSheet IsOpen="open" OnClose=… From="From" />`.
  - Parameter `From` (string?).
  - It is never dismissible and stores nothing (FR-001). Its text never depends on the amount.
  - Keep an `ElementReference` to the More button. In the sheet's `OnClose` handler, set `open = false`, re-render, then call `FocusAsync()` on that button so focus returns to it (FR-011, contract: focus returns to the opener).
- [X] T010 [US1] In `src/DigiByte.Web/Pages/DigiDollarMint.razor`, Amount step (the `card p-5` block that renders `dd-metal-badge`):
  - Add `aria-describedby="dd-look-note"` to the `dd-metal-badge` span.
  - Directly after the label/badge row `div`, render `<DdVaultLookNote From="@(Vm.Trial ? "/digidollar/mint?trial=1&step=amount" : "/digidollar/mint?step=amount")" />`.
  - This applies to real mints and the trial alike (Story 1, scenario 4). Depends on T009.
- [X] T011 [US1] In `src/DigiByte.Web/Pages/DigiDollarVault.razor`, in the hero plate after `<span class="dd-safe-tier">`:
  - Add an icon button (`DdIcon Name="info"`, 44×44 px hit area, `aria-label` `dd.look.moreLabel`) that opens a `DdVaultLooksSheet` whose `From` is the vault's own path `/digidollar/vaults/{Txid}/{Vout}`.
  - Wrap the name and button in an inline-flex span, so they stay on one line.
  - Keep an `ElementReference` to the info button and, in the sheet's `OnClose` handler, close the sheet and call `FocusAsync()` on it, the same as T009.
  - Do NOT add anything to the vault list rows, `DdVaultRow`, `DdVaultCard`, the redeem page or `DdUnlockReminder` (FR-014). Depends on T008.
- [X] T012 [P] [US1] Add styles to `src/DigiByte.Web/wwwroot/css/app.css` for:
  - `.dd-look-more`: a text-xs link-style button with a visible focus ring and a ≥ 24 px tap height;
  - the sheet's look rows (door, name, range on one line; range right-aligned, `tabular-nums`) and fact list.

  Light and dark mode. Nothing animated beyond the existing `scale-in`, which respects `prefers-reduced-motion`.
- [X] T013 [US1] Check the 360×740 layout by hand (quickstart step 10): on the Mint Amount step the note wraps to at most 2 lines, and the amount field and Next button stay visible without scrolling. Adjust spacing in `src/DigiByte.Web/wwwroot/css/app.css` if not.

**Checkpoint**: US1 works on its own. The sheet's guide link lands on the guide's Vault chapter even before US2; after US2 it lands on the looks section.

---

## Phase 4: User Story 2 - Find the answer in the DigiDollar guide (Priority: P1)

**Goal**: a "Bronze, Silver, Gold and Obsidian vaults" section in the guide's Your vault chapter, reachable at `?ch=vault&step=looks`, plus a cross-note under Lock periods (FR-004, FR-005, FR-006, FR-007).

**Independent Test**: quickstart steps 3 and 6. `/help/digidollar?ch=vault&step=looks` opens scrolled to the highlighted section; the Lock periods line links to it.

### Implementation for User Story 2

- [X] T014 [P] [US2] Add guide keys to both locale files, `src/DigiByte.Web/wwwroot/locales/en.json` and `es.json`, with the English text as in [data-model.md](data-model.md):
  - `dd.guide.vault.looks.title` ("Bronze, Silver, Gold and Obsidian vaults")
  - `dd.guide.vault.looks.body`
  - `dd.guide.numbers.tiers.notLooks`
  - `dd.guide.numbers.tiers.notLooksLink`
- [X] T015 [P] [US2] Create `src/DigiByte.Web/Components/DigiDollar/Guide/DdGuideVaultLooks.razor`:
  - `<section class="card dd-guide-sub @(Target == "looks" ? "is-target" : "")" id="dd-guide-vault-looks" aria-labelledby="dd-guide-vault-looks-h">`.
  - It holds an `<h4 id="dd-guide-vault-looks-h" tabindex="-1">` with `dd.guide.vault.looks.title`, a `<p>` with `dd.guide.vault.looks.body`, the same 4 rows as T008 (doors at `Size="56"`, names and ranges from `DdVaultText.Looks` and `LookAmount`) and the same 4 facts (`dd.look.fact.*`).
  - Parameter `Target` (string?).
  - Uses no wallet, mint or node service (the guide isolation test in `tests/DigiByte.Wallet.Tests/DigiDollarGuide/GuideIsolationTests.cs` must still pass).
- [X] T016 [US2] In `src/DigiByte.Web/Pages/DigiDollarGuide.razor`:
  - In `ChapterBody`, `case GuideChapter.Vault`, render `<DdGuideVaultLooks Target="@StepFor(GuideChapter.Vault)" />` after `<DdGuideVaultTimeline />`.
  - In `OnAfterRenderAsync`, extend the deep-link target: when `ch == GuideChapter.Vault && link.Step == "looks"`, scroll to `"dd-guide-vault-looks"`, the same way `Numbers` steps map to `"dd-guide-numbers-" + part`.
  - Depends on T005 and T015.
- [X] T017 [US2] In `src/DigiByte.Web/Components/DigiDollar/Guide/DdGuideCalculator.razor`, `tiers` section, after the `dd.guide.numbers.tiers.trial` paragraph, add `<p>` with `dd.guide.numbers.tiers.notLooks` and a link `<a href="#dd-guide-vault-looks">` with `dd.guide.numbers.tiers.notLooksLink`.
  - The link must move the guide to the section without a page reload. Use the existing `domHelpers.guideGoTo("dd-guide-vault-looks", "dd-guide-vault-looks-h", true)` via an `@onclick` with `@onclick:preventDefault`, injecting `IJSRuntime` as the guide page does.
  - Depends on T014.
- [X] T018 [US2] Confirm `DdGuideMintDemo` (`src/DigiByte.Web/Components/DigiDollar/Guide/DdGuideMintDemo.razor`) still draws no vault badge (research R8). If it does, render `<DdVaultLookNote From="@DigiDollarGuideRoutes.Path" />` under it (FR-007); otherwise make no change.

**Checkpoint**: US1 and US2 both work. The sheet's link lands on the highlighted section, and Back returns to the Mint step or the vault.

---

## Phase 5: User Story 3 - Find the answer on the Help page (Priority: P2)

**Goal**: a seventh question in Help's DigiDollar topic, found by searching tier, bronze, silver, gold or obsidian (FR-008, SC-004).

**Independent Test**: quickstart step 7. Searching Help for "gold" and "tier" shows the question; its amounts match the sheet; its link opens the looks section.

### Tests for User Story 3

- [X] T019 [P] [US3] Add failing tests in a new `tests/DigiByte.Wallet.Tests/DigiDollarGuide/HelpLooksTests.cs`. Load the locale files the way `tests/DigiByte.Wallet.Tests/LocaleFilesTests.cs` does (repo root via `src/src.sln`, `src/DigiByte.Web/wwwroot/locales/{code}.json`).
  - **English**: the key `help.digidollar.7.q` + " " + `help.digidollar.7.a` contains, case-insensitively, each of "tier", "bronze", "silver", "gold" and "obsidian".
  - **Spanish**: the same text contains "nivel", "bronce", "plata", "oro" and "obsidiana".
  - **Both**: `help.digidollar.7.a` contains `{0}`, `{1}`, `{2}` and the link `/help/digidollar?ch=vault&step=looks`.
  - **No other "tier"**: no `dd.look.*` or `dd.guide.vault.looks.*` value in `en.json` contains the word "tier" (FR-012).

### Implementation for User Story 3

- [X] T020 [US3] Add `help.digidollar.7.q` and `help.digidollar.7.a` to both `src/DigiByte.Web/wwwroot/locales/en.json` and `es.json`, with the English as in [data-model.md](data-model.md).
  - The Spanish question uses «niveles» in quotes, and the answer uses Bronce, Plata, Oro and Obsidiana.
  - Keep the `[…](/help/digidollar?ch=vault&step=looks)` markdown link, which Help already renders.
  - Makes T019 pass.
- [X] T021 [US3] In `src/DigiByte.Web/Pages/Help.razor`, DigiDollar topic (after the `help.digidollar.6.q` item), add a seventh item: `new(L.T("help.digidollar.7.q"), L.T("help.digidollar.7.a", Amt(1), Amt(2), Amt(3)))`.
  - `Amt(i)` is `DdVaultText.LookAmount(DdVaultText.Looks[i].StartCents, DigiDollarFormat.CultureFor(L.CurrentLocale))` (FR-009).
  - Search already matches question and answer text, so no change to `FilteredSections`.

**Checkpoint**: all three stories work on their own.

---

## Phase 6: Polish & Cross-Cutting Concerns

- [X] T022 [P] Add one line to `docs/UI_STYLE.md`, where the vault metal styles are described: the looks (Bronze, Silver, Gold, Obsidian) are display only, set by `DdVaultText.Looks`, and explained to users by `DdVaultLookNote` and `DdVaultLooksSheet` (spec 041).
- [X] T023 [P] Wording review across every new value in `src/DigiByte.Web/wwwroot/locales/en.json` and `es.json` (`dd.look.*`, `dd.guide.vault.looks.*`, `dd.guide.numbers.tiers.notLooks*`, `help.digidollar.7.*`). Check that:
  - no look is ranked;
  - "tier" or «niveles» appears only in `help.digidollar.7.q`;
  - Spanish metal names match `dd.vault.metal.*` (FR-010, FR-012).
- [X] T024 Run `dotnet build src/DigiByte.Web` and `dotnet test tests/DigiByte.Wallet.Tests`; both must pass, including `LocaleFilesTests`, `LocaleParityTests` and `GuideIsolationTests`.
- [ ] T025 Walk through [quickstart.md](quickstart.md) steps 1–11 in the running app (`digibyte-web` launch configuration), in English and Spanish, including a screen reader pass (step 9) and the 360 px check (step 10). Fix anything found in the files above.
  - Before release, run the five-person check behind SC-001 and SC-002: show the Mint Amount step with $1,000 entered to at least five people new to DigiDollar and ask "Does a Gold vault get anything a Bronze vault doesn't?" (at least 4 of 5 must answer no without opening anything); then let them read the guide and ask whether the vault's look and the lock period are the same thing (at least 4 of 5 must say no). Record the result in the PR description.

---

## Dependencies & Execution Order

### Phase Dependencies

- **Setup (Phase 1)**: none.
- **Foundational (Phase 2)**: after Setup. Blocks every story. T002 and T003 come before T004 and T005 (test first). T007 needs T002 (its tests) and T004.
- **US1 (Phase 3)**: after Foundational.
- **US2 (Phase 4)**: after Foundational. It doesn't need US1, but it uses the shared `dd.look.fact.*` keys from T006.
- **US3 (Phase 5)**: after Foundational (it needs `Looks` and `LookAmount`). It doesn't need US1 or US2.
- **Polish (Phase 6)**: after the stories you're shipping.

### User Story Dependencies

- **US1 (P1)**: independent. Its guide link improves once US2 lands, but works without it.
- **US2 (P1)**: independent.
- **US3 (P2)**: independent. Its link target is the section from US2; before US2 it opens the Vault chapter.

### Within Each User Story

- Tests (where listed) are written first and fail.
- Components come before the pages that use them: T008 → T011 and T009 → T010 in US1; T015 → T016 in US2.
- Locale keys come before the markup that reads them.

### Parallel Opportunities

- T002 and T003 (different test files).
- T008, T009 and T012 in US1 (different files).
- T014 and T015 in US2.
- Once Phase 2 is done, US1, US2 and US3 can proceed in parallel, with one caveat: T006, T014 and T020 all edit the same two locale files, so don't run those three at the same time.
- T022 and T023 in Polish.

---

## Parallel Example: User Story 1

```text
# After Phase 2, together:
Task: "T008 Create DdVaultLooksSheet.razor"
Task: "T009 Create DdVaultLookNote.razor"
Task: "T012 Add note and sheet styles to app.css"
# Then:
Task: "T010 Put the note on the Mint Amount step"   (needs T009)
Task: "T011 Info button on vault detail"            (needs T008)
```

## Implementation Strategy

### MVP First (User Story 1 Only)

1. Phase 1 and Phase 2 (T001–T007).
2. Phase 3 (T008–T013): the disclaimer is on the Mint screen and the vault detail screen.
3. **Stop and validate**: quickstart steps 1–5, 9 and 10. This alone answers the original concern for the minting page.

### Incremental Delivery

1. Foundation, then US1 (the Mint page disclaimer). Ship-ready.
2. Then US2 (guide section). The sheet's link now lands on the section.
3. Then US3 (Help question).
4. Then Polish (docs, wording review, full quickstart).

### Parallel Team Strategy

After Phase 2: one person on US1, one on US2 and US3. Agree an order for the locale file edits (T006 → T014 → T020) to avoid merge conflicts.

## Notes

- [P] = different files and no dependency on an unfinished task.
- No change to minting, pricing, locking, redeeming or storage (FR-013). If a task seems to need one, stop and update the spec.
- Commit after each phase with Conventional Commits, for example `feat(web): vault look note and sheet on Mint (spec 041 US1)`.
