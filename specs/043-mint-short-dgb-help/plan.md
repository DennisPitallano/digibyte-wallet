# Implementation Plan: Help for Minting Without Enough DGB

**Branch**: `feat/mint-short-dgb-help` | **Date**: 2026-12-16 | **Spec**: [spec.md](spec.md)

**Input**: Feature specification from `/specs/043-mint-short-dgb-help/spec.md`

## Summary

Four changes to the Mint screen and one to Receive, all in the wallet's web app:

- **Lock tiles**: an uncovered tile says "You have N%" where it said "More DGB" (US1).
- **Receive from the notice**: "Receive DGB" opens Receive with the picked lock's shortfall plus 2% filled in, a line saying where it came from, and a "Back to mint" link to the same amount and lock (US2).
- **Pinned Next on the Lock step**: the existing pinned-button component, pinned only while the bottom menu shows (under 1024 px), with a reason when disabled (US3).
- **10-year line**: when no lock is covered, the notice adds what the 10-year lock needs and how much more that is (US4).
- **Guide**: the "I don't have enough DGB to mint" answer mentions the shares and the filled-in Receive amount (FR-016).

Technical approach:

- **Figures in the view model, tested there**: `CoverShare` (static, from DGB available and DGB needed), `ReceiveShortfallSats`, `LongestLockNeedSats` and `ShowsLongestLock` on `DigiDollarMintViewModel`; `CoverShare(LockTier)` on `IDdMintDisplay` so the guide demo returns none ([R1](research.md#r1-the-share-on-each-tile), [R4](research.md#r4-the-10-year-line)).
- **Addresses in route helpers, tested there**: `DigiDollarMintRoutes.ReceiveFor` / `LockStep` and a new `ReceiveRoutes.FromQuery` parser. Nothing in an address can skip a step or carry anything but numbers ([R2](research.md#r2-receive-taking-an-amount), [R3](research.md#r3-back-to-mint)).
- **Reuse**: `StickyAction` (spec 026) with a class that turns pinning off from 1024 px ([R5](research.md#r5-pinning-the-lock-steps-next-button)); `CompactDgb` for million-plus figures.
- **No new service, storage or network call.** Minting rules, `FundsCover` guards and the trial are untouched.

Changes to the spec during planning:

- **FR-011**: the 10-year line is hidden whenever the 10-year lock is picked, on either step (US4 scenario 3 already said so; FR-011 only named the Lock step) ([R4](research.md#r4-the-10-year-line)).
- **FR-008**: "the wallet's tablet width" is the 1024 px width where the bottom menu becomes the side rail ([R5](research.md#r5-pinning-the-lock-steps-next-button)).

## Dependency

This builds on spec 042 (PR DennisPitallano/digibyte-wallet#190, branch `feat/mint-lock-preview`, not merged on 2026-12-16): `MintInsteadCents`, `ShortfallUsdCents`, `OffersChangeAmount`, `AmountIsPreviewOnly`, `DigiDollarMintRoutes` and the Lock step's "Minting $X" all come from it. Implementation starts once #190 is merged (then rebase this branch on `main`), or on a branch cut from `feat/mint-lock-preview`.

## Technical Context

**Language/Version**: C# 14 / .NET 10, Blazor WebAssembly (`DigiByte.Web`)

**Primary Dependencies**: existing only: `DigiByte.Wallet` (quote model), `DigiByte.Crypto` (lock tiers), Tailwind CSS

**Storage**: N/A (the Receive amount lives in the address and the page's state; nothing saved)

**Testing**: xUnit in `tests/DigiByte.Wallet.Tests` (new `DigiDollarMint/MintShortHelpTests.cs` and new `ReceiveAmountQueryTests.cs`, building quotes the way `DigiDollarMint/MintPricingTests.cs` does; existing mint tests must keep passing), plus the by-hand checks in [quickstart.md](quickstart.md), including the real-phone check (FR-010)

**Target Platform**: browser PWA and installed app (desktop and mobile, 360 px and up)

**Project Type**: web app (client only for this feature)

**Performance Goals**: no extra quotes. Shares and the 10-year line are arithmetic on the last quote; "Back to mint" quotes once, as opening the Lock step does.

**Constraints**: nothing may be sent short (SC-005). The guide demo reads no wallet data (spec 040 FR-008). Address values are re-checked and never skip a step.

**Scale/Scope**: two pages (Mint, Receive), one component (`DdTierPicker`), the display interface and demo, two route helpers, about eight strings in two languages

## Constitution Check

*GATE: Must pass before Phase 0 research. Re-check after Phase 1 design.*

| Principle | Check | Result |
|---|---|---|
| I. Self-Custody | No keys, seeds or passwords are touched. New address values are a DGB amount, a dollar amount and a lock number, all same-origin. | Pass |
| II. In-Browser Cryptography | Signing unchanged. The Receive request is the same payment link the page already builds from a typed amount. | Pass |
| III. Test-First | `DigiByte.Wallet/` and `DigiByte.Crypto/` unchanged. The new figures and parsers in `DigiByte.Web/Services` get tests first ([R7](research.md#r7-tests-constitution-iii)). | Pass |
| IV. Boundary Discipline | All changes in `DigiByte.Web`. `StickyAction` is reused from `Components/Multisig`; no lower layer gains a reference. | Pass |
| V. Resilience | No new backend dependency. Without a quote nothing new shows and Receive opens bare. | Pass |
| Security & Custody | The Receive amount is parsed strictly (invariant, at most 8 decimals, above 0, at most the request maximum) and only pre-fills the panel, which the person sees before sharing. "Back to mint" is built from parsed numbers, never a URL from the address (no open redirect). | Pass |
| Workflow | Spec and clarify done. Conventional Commits. `docs/PROCESS_FLOWS.md` mint-flow text and `CHANGELOG.md` checked during implementation. | Pass |

Post-design re-check: the contracts and data model add nothing that changes the results above. **All gates pass. No complexity tracking needed.**

## Project Structure

### Documentation (this feature)

```text
specs/043-mint-short-dgb-help/
├── spec.md
├── plan.md               # this file
├── research.md           # R1–R7
├── data-model.md
├── quickstart.md
├── contracts/
│   ├── ui-mint-short-help.md
│   └── receive-from-mint.md
├── checklists/requirements.md
└── tasks.md              # next: /speckit-tasks
```

### Source Code (repository root)

```text
src/DigiByte.Web/
├── Services/
│   ├── DigiDollarMintViewModel.cs   # CoverShare, ReceiveShortfallSats, NoTileCovered, LongestLockNeedSats, ShowsLongestLock
│   ├── IDdMintDisplay.cs            # + CoverShare(LockTier)
│   ├── DemoMintDisplay.cs           # CoverShare → null
│   ├── DigiDollarMintRoutes.cs      # + ReceiveFor, LockStep, LockStepFromQuery
│   └── ReceiveRoutes.cs             # new: FromQuery (amount, mint, tier, trial)
├── Components/DigiDollar/
│   └── DdTierPicker.razor           # "You have N%" in place of "More DGB"; label in words
├── Components/Multisig/
│   └── StickyAction.razor           # + Class parameter
├── Pages/
│   ├── DigiDollarMint.razor         # Receive link, 10-year line, pinned Next, ?step=lock&amount=&tier=
│   └── Receive.razor                # reads the query: request panel, "from mint" line, Back to mint
├── wwwroot/css/app.css              # .sticky-action-phone (static from 1024 px)
└── wwwroot/locales/{en,es}.json     # new strings and the guide answer (CRLF)

tests/DigiByte.Wallet.Tests/
├── DigiDollarMint/MintShortHelpTests.cs   # new: shares, Receive amount, 10-year line, routes
└── ReceiveAmountQueryTests.cs             # new: ReceiveRoutes.FromQuery
```

**Structure Decision**: everything stays in `DigiByte.Web` and its existing test project. No new project, and no change to `DigiByte.Wallet` or `DigiByte.Crypto`.

## Complexity Tracking

None: no constitution violations.
