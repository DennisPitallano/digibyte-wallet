---
description: "Tasks for 044: mint help after DGB is sent"
---

# Tasks: Mint Help After DGB Is Sent

**Input**: Design documents from `/specs/044-mint-dgb-arrival/`

**Prerequisites**: [plan.md](plan.md), [spec.md](spec.md), [research.md](research.md), [data-model.md](data-model.md), [contracts/](contracts/), [quickstart.md](quickstart.md)

**Tests**: included. The constitution (Principle III) and [research R7](research.md#r7-tests-constitution-iii) call for tests of the helper and the view-model states. Write each story's tests first and **run them and see them fail** before the code. There is no bUnit for the web app: razor changes are checked with the [quickstart](quickstart.md).

**Organization**: by user story, so each can be built and checked on its own.

## Format: `[ID] [P?] [Story] Description`

- **[P]**: can run in parallel (different files, no dependency on an unfinished task)
- **[Story]**: US1–US3 from spec.md
- Paths are from the repository root.

---

## Phase 1: Setup

- [X] T001 Confirm the branch `feat/mint-dgb-arrival` contains spec 043 (`ReceiveRoutes` in `src/DigiByte.Web/Services/ReceiveRoutes.cs`, `ReceiveShortfallSats` and `CoverShare` in `src/DigiByte.Web/Services/DigiDollarMintViewModel.cs`). If PRs #190 and #191 have merged, rebase on `main` first.
- [X] T002 Baseline: `dotnet build src/DigiByte.Web`, then `dotnet test tests/DigiByte.Wallet.Tests --filter "FullyQualifiedName!~LiveExplorerBenchmarks"` in the background; record the failures before any change.

---

## Phase 2: Foundational

**Purpose**: the shared helper and the strings, so later tasks don't edit the same lines.

- [X] T003 [P] Create `tests/DigiByte.Wallet.Tests/DdArrivalTests.cs`: `DdArrival.IncomingUnconfirmedSats` counts only `Direction == Received` with `Confirmations == 0` (sent and confirmed ignored, empty → 0, never negative); `DdArrival.ArrivedSince(baseline, txs)` sums incoming transactions whose id isn't in the baseline, sets `AnyUnconfirmed` when one of them has 0 confirmations, ignores sends and baseline ids. Run and see them fail (the type doesn't exist yet).
- [X] T004 Create `src/DigiByte.Web/Services/DdArrival.cs` (CRLF): static `IncomingUnconfirmedSats(IEnumerable<TransactionRecord>)` and `ArrivedSince(IReadOnlySet<string>, IEnumerable<TransactionRecord>)` returning `readonly record struct DdArrived(long Sats, bool AnyUnconfirmed)` ([R2](research.md#r2-one-helper-for-arriving-dgb)). T003 passes.
- [X] T005 [P] Add to `src/DigiByte.Web/wwwroot/locales/en.json` (CRLF), beside the related keys, the strings from [contracts/ui-mint-arriving.md](contracts/ui-mint-arriving.md) and [contracts/receive-arrived.md](contracts/receive-arrived.md): `dd.mint.arriving.covers`, `dd.mint.arriving.partly`, `dd.mint.arriving.slow`, `dd.mint.arriving.confirmed`, `dd.mint.lock.arriving`, `dd.mint.lock.arrivingAria`, `receive.arrived.title`, `receive.arrived.all`, `receive.arrived.some`, `receive.arrived.waiting`.
- [X] T006 [P] The same ten keys in Spanish in `src/DigiByte.Web/wwwroot/locales/es.json` (CRLF), as written in the contracts ("En camino" for the tile line).

**Checkpoint**: helper tested, strings in both languages.

---

## Phase 3: User Story 1 - Know that the DGB is on its way, not missing (Priority: P1) 🎯 MVP

**Goal**: the Mint screen sees incoming unconfirmed DGB, says it is waiting for a confirmation, watches every 15 s while short, and re-quotes by itself once it confirms.

**Independent Test**: quickstart checks 1–3 (a short wallet receives DGB while the Lock step is open).

### Tests for User Story 1

- [X] T007 [US1] Create `tests/DigiByte.Wallet.Tests/DigiDollarMint/MintArrivalTests.cs` (quotes built as in `MintShortHelpTests`, an `incomingUnconfirmed` delegate and the view model's `now` clock injected): `ArrivalState` is `None` with no arriving DGB, no quote, or a covering quote; `Covers` when confirmed + arriving ≥ the quote's need; `Partly` otherwise; the trial too. `ReceiveShortfallSats` is null in `Covers` and (shortfall − arriving) × 1.02 rounded up to whole DGB in `Partly`; `RemainingShortfallSats` is shortfall − arriving in `Partly`; `ShortfallUsdCents` is null in `Covers` and the remaining shortfall's worth in `Partly`; the 10-year figures stay on confirmed DGB. `TakesLong` false at 9:59 and true at 10:00 after `ArrivingSince`; cleared when arriving DGB returns to 0. `ArrivingCovers(tier)` true only for a short tile that confirmed + arriving covers; false for covered tiles. Run and see them fail.
- [X] T008 [US1] In the same file, tests for the watch: `ArrivalTickAsync` updates `ArrivingSats` without quoting when confirmed DGB is unchanged; re-quotes once when the confirmed balance is higher than the balance read at the last quote, and **not** when only `HeldSats` makes the balance higher than the quote's `AvailableSats`; sets `JustConfirmed` when that quote covers after arriving DGB was seen; `SetTier`, `SetAmount`, `Start` and `LeaveStep()` clear `JustConfirmed`; a failed read leaves `ArrivingSats` as it was; a wallet switch mid-tick changes nothing; after arriving DGB confirms and before the fresh quote is in, `ArrivalState` stays on the waiting state (`SawArriving`), not the full shortfall; `LeaveStep()` clears `ArrivingSince`, so `TakesLong` is false on a later visit. Run and see them fail.

### Implementation for User Story 1

- [X] T009 [US1] In `src/DigiByte.Web/Services/DigiDollarMintViewModel.cs`: new optional constructor delegate `Func<Task<long?>>? incomingUnconfirmed`; `ArrivingSats`, `ArrivalState` (enum in the same file or `DdArrival.cs`), `ArrivingSince`, `TakesLong`, `JustConfirmed`, `ArrivingCovers(LockTier)`; `RemainingShortfallSats`; `ReceiveShortfallSats` and `ShortfallUsdCents` from the remaining shortfall in `Partly`, null in `Covers`; `LeaveStep()` clearing `JustConfirmed` ([R4](research.md#r4-notice-states), [data-model](data-model.md)). Keep `AvailableSats`, `FundsCover`, `CoverShare`, `MintInsteadCents` and the 10-year figures on confirmed DGB only (FR-004).
- [X] T010 [US1] Same file: `ArrivalCheck` = 15 s, `_confirmedAtQuote` (set whenever a quote is taken), `_sawArriving`, `WatchArrival()`, `StopArrivalWatch()`, `ArrivalTickAsync(ct)` built like `WatchOracle()` / `OracleTickAsync` ([R3](research.md#r3-the-mint-screens-watch)); stop the watch in `Start`, `FollowWallet` and `Dispose`. T007–T008 pass.
- [X] T011 [US1] In `src/DigiByte.Web/Program.cs`, pass `incomingUnconfirmed` to the view model: `WalletService.LoadTransactionHistoryAsync(0, 50)`, null when `!load.Complete`, else `DdArrival.IncomingUnconfirmedSats(load.Transactions)`.
- [X] T012 [P] [US1] `src/DigiByte.Web/Services/IDdMintDisplay.cs`: add `bool ArrivingCovers(LockTier tier)`; `src/DigiByte.Web/Services/DemoMintDisplay.cs`: return false.
- [X] T013 [US1] `src/DigiByte.Web/Components/DigiDollar/DdTierPicker.razor`: under the share of a tile where `Vm.ArrivingCovers(tier)`, add `dd.mint.lock.arriving`; add `dd.mint.lock.arrivingAria` to its label. Never "Covered" from arriving DGB.
- [X] T014 [US1] `src/DigiByte.Web/Pages/DigiDollarMint.razor` `NoticeView`: `Covers` → `dd.mint.arriving.covers`, no shortfall dollar line, no 10-year line, no "Receive DGB" or "Mint $X instead" ("Change amount" stays); `Partly` → `RemainingShortfallSats` with `dd.mint.err.insufficientDgb`, its dollar line from `ShortfallUsdCents`, the 10-year line as in spec 043, plus `dd.mint.arriving.partly`; `TakesLong` adds `dd.mint.arriving.slow`; `JustConfirmed` shows `dd.mint.arriving.confirmed` in a `role="status"` element ([contract](contracts/ui-mint-arriving.md)).
- [X] T015 [US1] Same page: call `Vm.WatchArrival()` when the Amount or Lock step shows a shortfall notice or arriving DGB, `Vm.StopArrivalWatch()` on Review, Sealing, leaving and dispose; `Vm.LeaveStep()` on every step change; re-render on the view model's `Changed`. Nothing moves to Review by itself.

**Checkpoint**: quickstart checks 1–3 pass; Next never enables from unconfirmed DGB.

---

## Phase 4: User Story 2 - See on Receive that the DGB has arrived (Priority: P1)

**Goal**: Receive opened from the Mint notice says when DGB arrives and offers "Back to mint" as its main button.

**Independent Test**: quickstart check 5.

- [X] T016 [US2] `src/DigiByte.Web/Pages/Receive.razor`: when `fromMint?.MintTarget` is not null, set `arrivalBaseline` (incoming transaction ids) from the first complete history load (`CheckForPaymentsAsync` or `LoadHistoryAsync`, whichever completes first); on each later `CheckForPaymentsAsync`, `arrived = DdArrival.ArrivedSince(arrivalBaseline, load.Transactions)` ([R5](research.md#r5-receive-noticing-the-payment)).
- [X] T017 [US2] Same page: when `arrived.Sats > 0`, show above the QR code a `role="status"` `aria-live="polite"` message: `receive.arrived.title`, `receive.arrived.all` or `receive.arrived.some` (against `fromMint.AmountDgb`), `receive.arrived.waiting` while `AnyUnconfirmed`, and "Back to mint" as `btn-primary` to `MintTarget`; hide spec 043's secondary "Back to mint" link while it shows. Never navigate by itself; plain `/receive` unchanged ([contract](contracts/receive-arrived.md)).

**Checkpoint**: quickstart check 5 passes.

---

## Phase 5: User Story 3 - Find the same help in Help (Priority: P3)

- [X] T018 [US3] Update `help.digidollar.2.a` in `src/DigiByte.Web/wwwroot/locales/en.json` and `es.json` (CRLF): step 3 gains the shares, **Receive DGB**, **Back to mint** and the one confirmation sentence ([contract](contracts/ui-mint-arriving.md#help)). Keep the four numbered steps.

---

## Phase 6: Polish & Cross-Cutting Concerns

- [X] T019 [P] Update the mint flow in `docs/PROCESS_FLOWS.md` (arriving DGB, the 15-second watch, Receive's message) and add an `Unreleased` entry to `CHANGELOG.md`.
- [ ] T020 Browser check (quickstart check 7) at 360 px, light and dark: the waiting notice, the "Arriving" line in both languages and the Receive message fit. Checks 1–3 and 5 need real DGB: ask the owner to send it; don't send it yourself. **Partly done (2026-12-16)**: on an empty mainnet test wallet at 360 px, Receive opened from the mint shows spec 043's "Back to mint" and no arrived message, and Help's new step 3 renders in full. The Mint screen's states could not be seen: the network's oracle was waiting for a price, so no quote. **Preview check (2026-12-16, later)** with a temporary local fake for the arriving DGB (never committed): at 360 px, Partly (50,000 DGB) and Covers (300,000 DGB) show as the contract says, every tile says "Arriving", and the line under Next agreed with the notice once `LockNextReasonKey` was added. Spanish at 360 px: "Ya vienen suficientes DGB", the "Lo comprobamos cada 15 segundos" line and "Esperando la confirmación de tus DGB" under Siguiente fit in Covers, and the Partly notice fits. Still needs real DGB from the owner: "you can mint now", the 10-minute hint and Receive's arrived card in light and dark.
- [X] T021 Run the whole `dotnet test tests/DigiByte.Wallet.Tests` in the background; compare with T002. Result: 5,480 passed, 1 failed (`ChangeAddressTests.Discovery_WhenExplorerIsDown_DoesNotBreakBalance_AndRetriesLater`, passes on three reruns: a timing flake outside this change).
- [X] T022 Commit by story with Conventional Commits ending with the co-author line; do not push without the owner's go-ahead.

---

## Dependencies & Execution Order

- **Setup (T001–T002)** → **Foundational (T003–T006)** → stories. T004 needs T003 (test first).
- **US1** needs T004 (`DdArrival`) and T005–T006. **US2** needs T004–T006 and nothing from US1. **US3** needs nothing but Phase 1.
- Within US1: T007–T008 → T009 → T010 → T011, T012 → T013 → T014 → T015. T009–T010 share the view model; T013–T015 share razor files one at a time.
- `en.json`/`es.json`: T005, T006 and T018 touch different keys of the same files; T005 and T006 are different files and can run together, T018 after them.
- **Polish**: T019 any time after Phase 2; T020–T022 last.

## Parallel Examples

- Phase 2: T003 alongside T005 and T006.
- US1: T012 alongside T009–T011.
- Across stories: US2 (Receive.razor) alongside US1's view-model work; US3 after Phase 2.

## Implementation Strategy

1. **MVP**: Setup, Foundational, US1 → the Mint screen explains DGB on its way and fixes itself when it confirms. Check and commit.
2. **US2**: the Receive message. Check and commit.
3. **US3** and Polish: Help, docs, changelog, full test run.
