# Implementation Plan: Preview Lock Periods Without Enough DGB

**Branch**: `042-mint-lock-preview` (spec folder; the git branch is chosen at commit time) | **Date**: 2026-12-15 | **Spec**: [spec.md](spec.md)

**Input**: Feature specification from `/specs/042-mint-lock-preview/spec.md`

## Summary

Four changes, all in the wallet's web app:

- **Mint screen**: an amount the DGB can't cover can still go on to the Lock step. The Amount step's button reads "See lock periods" when no lock period is covered. The Lock step words its shortfall notice for that step. Review and sending stay closed until the picked lock is covered.
- **Guide and Help texts**: the "not enough DGB" answer, the mint demo's Amount and Lock captions, and Help's "How do I mint" answer describe the preview, in English and Spanish.
- **Guide mint demo**: the Amount step takes a typed amount or a preset. It pauses the demo, every later step follows it at the sample price, and an invalid amount blocks moving on.
- **Mint for real**: carries a changed demo amount into the real Amount step, also through unlock.

Technical approach:

- **One rule change**: `AmountCanContinue` needs a quote, not a covered one (trials excepted). Every downstream guard already keys on `FundsCover`, so nothing can be sent short ([research R1](research.md#r1-what-lets-the-amount-step-go-on)).
- **Small additions**:
  - Mint view model: `AmountIsPreviewOnly` for the label.
  - Strings: one Lock-step notice key.
  - Demo: `DemoMintDisplay.AtAmount` and a `CanLeave` check on `DemoPlayer`.
  - Mint page: reads an `amount=` query parameter.
- **No new service, storage or network call.** The guide still reads no wallet data.

Changes to the spec during planning:

- **FR-013**: through the welcome screen (no wallet) the demo amount is not kept, since welcome has no return path. Through unlock it is ([R7](research.md#r7-carrying-the-demo-amount-into-the-real-mint-fr-013)).
- **FR-010**: now also covers the Help page's "How do I mint DigiDollar?" answer, which lists the mint steps ([R5](research.md#r5-the-guides-texts-and-the-help-answer-fr-010)).

## Technical Context

**Language/Version**: C# 14 / .NET 10, Blazor WebAssembly (`DigiByte.Web`)

**Primary Dependencies**: existing only: `DigiByte.Wallet` (mint service, quote model), `DigiByte.Crypto` (lock tiers), Tailwind CSS

**Storage**: N/A (in-memory screen state; no new persisted data)

**Testing**: xUnit in `tests/DigiByte.Wallet.Tests` (`DigiDollarMint/`, `DigiDollarGuide/`), plus the by-hand checks in [quickstart.md](quickstart.md)

**Target Platform**: browser PWA (desktop and mobile, 360 px and up)

**Project Type**: web app (client only for this feature)

**Performance Goals**: the preview uses the same quote calls as today. Changing the picked lock re-quotes once, as now. The demo rebuilds its sample locally on each valid keystroke.

**Constraints**: nothing may be sent with too little DGB (SC-003). The guide must not read wallet data or contact the node (spec 040 FR-008, FR-012a). It must work offline.

**Scale/Scope**: two pages (Mint, Guide), one component (the mint demo), one player class, about six strings in two languages

## Constitution Check

*GATE: Must pass before Phase 0 research. Re-check after Phase 1 design.*

| Principle | Check | Result |
|---|---|---|
| I. Self-Custody | No keys, seeds or passwords are touched. The only new data passed is a dollar amount in a same-origin URL. | Pass |
| II. In-Browser Cryptography | Signing is unchanged and still behind the Review slide. No server role is added. | Pass |
| III. Test-First | `DigiByte.Wallet/` and `DigiByte.Crypto/` are not changed. The `DigiByte.Web` view-model and demo logic still get tests in `tests/DigiByte.Wallet.Tests` ([R8](research.md#r8-tests-constitution-iii)): the rule that nothing short can be sent, the label rule, `AtAmount`, `CanLeave` and the query parser. | Pass |
| IV. Boundary Discipline | Changes stay in `DigiByte.Web`. Nothing new references a lower layer, and the quote model is reused. | Pass |
| V. Resilience | No new backend dependency. With no quote (node unreachable, oracle waiting) the Amount step stays blocked, as today. The guide demo works offline. | Pass |
| Security & Custody | No CSP, auth or address-handling change. The `amount` query value is re-checked against the range and never skips a step. | Pass |
| Workflow | Spec, clarify and plan done. Commits use Conventional Commits. Spec 016's acceptance scenario 1 is updated in the same change (already drafted). `docs/` is checked for mint-flow text (`PROCESS_FLOWS.md`) during implementation. | Pass |

Post-design re-check: the contracts and data model add nothing that changes the results above. **All gates pass. No complexity tracking needed.**

## Project Structure

### Documentation (this feature)

```text
specs/042-mint-lock-preview/
├── spec.md
├── plan.md               # this file
├── research.md           # R1–R8
├── data-model.md
├── quickstart.md
├── contracts/
│   ├── ui-mint-preview.md
│   └── ui-guide-demo-amount.md
├── checklists/requirements.md
└── tasks.md              # next: /speckit-tasks
```

### Source Code (repository root)

```text
src/DigiByte.Web/
├── Services/
│   ├── DigiDollarMintViewModel.cs      # AmountCanContinue (drafted), AmountIsPreviewOnly
│   ├── DigiDollarMintRoutes.cs         # new: AmountFromQuery parser for ?amount=
│   ├── DemoMintDisplay.cs              # AtAmount
│   └── DigiDollarGuideDemo.cs          # DemoPlayer.CanLeave (Next, timer, JumpTo)
├── Pages/
│   └── DigiDollarMint.razor            # button label, Lock-step notice key, ?amount=
├── Components/DigiDollar/Guide/
│   ├── DdGuideMintDemo.razor           # amount field + presets, door look, Mint for real link
│   └── DdGuidePlayer.razor             # Next disabled when !CanLeave
└── wwwroot/locales/{en,es}.json        # new and changed strings

tests/DigiByte.Wallet.Tests/
├── DigiDollarMint/MintPricingTests.cs  # preview rules (one test drafted)
├── DigiDollarMint/MintViewModelTests.cs
└── DigiDollarGuide/GuideDemoAmountTests.cs  # new

specs/016-digidollar-mint-redeem-service/spec.md  # US8 scenario 1 (drafted)
```

**Structure Decision**: everything stays in `DigiByte.Web` and its existing test project. No new project, and no change to `DigiByte.Wallet` or `DigiByte.Crypto`.

### Already in the working tree

Drafted before the spec and not yet tested:

- the `AmountCanContinue` change
- a summary comment in `DigiDollarMint.razor`
- the renamed test `ShortForEveryLock_CanPreviewTheLocks_ButNoneIsCovered`
- the rewording of spec 016's acceptance scenario 1

The tasks keep these drafts and add tests and checks for them; they don't start over.

## Complexity Tracking

None: no constitution violations.
