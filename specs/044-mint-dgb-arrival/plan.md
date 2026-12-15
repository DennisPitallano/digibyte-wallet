# Implementation Plan: Mint Help After DGB Is Sent

**Branch**: `feat/mint-dgb-arrival` | **Date**: 2026-12-16 | **Spec**: [spec.md](spec.md)

**Input**: Feature specification from `/specs/044-mint-dgb-arrival/spec.md`

## Summary

Three changes, all in the wallet's web app:

- **Mint screen, DGB on its way (US1)**: the view model learns the wallet's incoming unconfirmed DGB, keeps checking every 15 seconds while the notice shows a shortfall, and the notice says "waiting for a confirmation" (with the 10-minute hint), tiles add "Arriving", and once the DGB confirms the screen re-quotes and says "Your DGB is confirmed — you can mint now".
- **Receive, "Your DGB arrived" (US2)**: when opened from the Mint notice, Receive notes the incoming payments it sees first, then adds up new incoming ones and shows a message with "Back to mint" as its main button.
- **Help (US3)**: the "How do I mint DigiDollar?" answer, in English and Spanish.

Technical approach:

- **Incoming unconfirmed DGB from the history list, not the balance** ([R1](research.md#r1-incoming-unconfirmed-dgb)): the balance's pending figure is a net that outgoing sends pull down, and the full-read path has none. The wallet's own history load already marks each transaction `Received`/`Sent` with its confirmations.
- **One pure helper for both pages** ([R2](research.md#r2-one-helper-for-arriving-dgb)): `DdArrival` sums incoming unconfirmed DGB from a history list and, given a starting set of transaction ids, what arrived since. Tested without a browser.
- **A watch loop like the oracle wait** ([R3](research.md#r3-the-mint-screens-watch)): `DigiDollarMintViewModel` gets `WatchArrival()` / `ArrivalTickAsync()` beside `WatchOracle()` / `OracleTickAsync()`, on a 15-second `PeriodicTimer`, stopped when covered, on a step change or on dispose.
- **State on the view model, tested there** ([R4](research.md#r4-notice-states)): `ArrivingSats`, `ArrivalState` (None / Covers / Partly), `ArrivingSince`, `TakesLong`, `JustConfirmed` (cleared by `LeaveStep()` on every step change), `ArrivingCovers(LockTier)`, `RemainingShortfallSats`; `ReceiveShortfallSats` counts arriving DGB.
- **Receive reuses its 15-second payment check** ([R5](research.md#r5-receive-noticing-the-payment)): no new loop or network call.
- **No new service, storage or network call beyond the history read the wallet already does.** Minting rules and `FundsCover` guards are untouched: arriving DGB never enables Next.

## Dependency

Builds on spec 043 (PR DennisPitallano/digibyte-wallet#191, branch `feat/mint-short-dgb-help`, itself on spec 042's #190). `ReceiveRoutes`, `DigiDollarMintRoutes.ReceiveFor`, `ReceiveShortfallSats`, `CoverShare` and the "Back to mint" link come from it. This branch is cut from `feat/mint-short-dgb-help`; rebase on `main` once #190 and #191 merge.

## Technical Context

**Language/Version**: C# 14 / .NET 10, Blazor WebAssembly (`DigiByte.Web`)

**Primary Dependencies**: existing only: `DigiByte.Wallet` (`WalletService.LoadTransactionHistoryAsync`, `TransactionRecord`, `WalletBalance`), Tailwind CSS

**Storage**: N/A (the Receive baseline and the Mint watch live in page and view-model state; nothing saved)

**Testing**: xUnit in `tests/DigiByte.Wallet.Tests`: new `DigiDollarMint/MintArrivalTests.cs` (view-model states, watch tick, tiles, Receive amount) and `DdArrivalTests.cs` (the helper), building quotes as `MintShortHelpTests` does; existing mint tests keep passing. By-hand checks in [quickstart.md](quickstart.md).

**Target Platform**: browser PWA and installed app (desktop and mobile, 360 px and up)

**Project Type**: web app (client only)

**Performance Goals**: every 15 seconds on the Mint screen, only while it is short: one balance read and one history read (the same cached, change-only reads Home and Receive already make), and one quote only when confirmed DGB grows. Nothing while covered.

**Constraints**: nothing may be minted from unconfirmed DGB (FR-013). The guide demo reads no wallet data (spec 040 FR-008): `DemoMintDisplay.ArrivingCovers` returns false. Locale files keep CRLF.

**Scale/Scope**: two pages (Mint, Receive), `DdTierPicker`, the view model, the display interface and demo, one new helper, about ten strings in two languages, Help's answer

## Constitution Check

*GATE: Must pass before Phase 0 research. Re-check after Phase 1 design.*

| Principle | Check | Result |
|---|---|---|
| I. Self-Custody | No keys, seeds or passwords touched. Reads only the wallet's own history, already loaded by Receive and Home. | Pass |
| II. In-Browser Cryptography | Signing and minting unchanged. | Pass |
| III. Test-First | `DigiByte.Wallet/` and `DigiByte.Crypto/` unchanged. `DdArrival` and the view-model states get tests first ([R7](research.md#r7-tests-constitution-iii)). | Pass |
| IV. Boundary Discipline | All changes in `DigiByte.Web`; the view model takes a new delegate in `Program.cs` like its existing `availableSats`. | Pass |
| V. Resilience | A failed history read changes nothing on screen (the notice stays as in spec 043) and the next tick tries again. | Pass |
| Security & Custody | Unconfirmed DGB is shown, never spent: `FundsCover` and Next still rest on the quote's confirmed figure. No new address values. | Pass |
| Workflow | Spec and clarify done. Conventional Commits. `docs/PROCESS_FLOWS.md` and `CHANGELOG.md` updated during implementation. | Pass |

Post-design re-check: nothing in the contracts or data model changes these results. **All gates pass. No complexity tracking needed.**

## Project Structure

### Documentation (this feature)

```text
specs/044-mint-dgb-arrival/
├── spec.md
├── plan.md               # this file
├── research.md           # R1–R7
├── data-model.md
├── quickstart.md
├── contracts/
│   ├── ui-mint-arriving.md
│   └── receive-arrived.md
├── checklists/requirements.md
└── tasks.md              # next: /speckit-tasks
```

### Source Code (repository root)

```text
src/DigiByte.Web/
├── Program.cs                        # + incomingUnconfirmed delegate for the view model
├── Services/
│   ├── DdArrival.cs                  # new: IncomingUnconfirmedSats, ArrivedSince
│   ├── DigiDollarMintViewModel.cs    # ArrivingSats, ArrivalState, watch loop, JustConfirmed, ArrivingCovers
│   ├── IDdMintDisplay.cs             # + ArrivingCovers(LockTier)
│   └── DemoMintDisplay.cs            # ArrivingCovers → false
├── Components/DigiDollar/
│   └── DdTierPicker.razor            # "Arriving" under the share; label in words
├── Pages/
│   ├── DigiDollarMint.razor          # waiting / partly / confirmed notice; start and stop the watch
│   └── Receive.razor                 # baseline, "arrived" message with Back to mint
└── wwwroot/locales/{en,es}.json      # new strings and help.digidollar.2.a (CRLF)

tests/DigiByte.Wallet.Tests/
├── DdArrivalTests.cs                         # new
└── DigiDollarMint/MintArrivalTests.cs        # new
```

**Structure Decision**: everything stays in `DigiByte.Web` and its test project; no change to `DigiByte.Wallet` or `DigiByte.Crypto`.

## Complexity Tracking

None: no constitution violations.
