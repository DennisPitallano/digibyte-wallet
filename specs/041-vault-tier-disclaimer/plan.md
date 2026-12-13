# Implementation Plan: Vault Tier Disclaimer (Bronze, Silver, Gold, Obsidian)

**Branch**: `feat/vault-tier-disclaimer` | **Date**: 2026-12-13 | **Spec**: [spec.md](spec.md)

**Input**: Feature specification from `/specs/041-vault-tier-disclaimer/spec.md`

## Summary

Explain that a vault's look (Bronze, Silver, Gold, Obsidian) only reflects the amount minted. The explanation goes in five places:

- **Mint screen, Amount step**: a fixed one-line note under the badge, plus a "More" button.
- **Vault detail screen**: an info button next to the look's name.
- **One shared bottom sheet**: opened by both buttons above. It lists the four looks with the amount at which each starts, the four "it doesn't" facts, and a link to the guide.
- **DigiDollar guide**: a new "Vault looks" section in the Your vault chapter, reachable at `?ch=vault&step=looks`, plus a one-line cross-note under Lock periods.
- **Help page**: a seventh question in the DigiDollar topic.

Technical approach:

- **One source for the amounts.** `DdVaultText.Tier` is rebuilt over a small ordered table (`DdVaultText.Looks`). The badge, the sheet, the guide and Help all read their amounts from that table, so they can't drift apart (FR-009). The thresholds stay as they are.
- **Reuse.** The note and its "More" button are one component (`DdVaultLookNote`), and the sheet is one component (`DdVaultLooksSheet`). The sheet follows the existing bottom-sheet pattern (`LabsSheet`). It opens over the page, so nothing entered on the Mint screen is lost (FR-002, SC-003).
- **The guide** gains a `looks` step on the Vault chapter in `DigiDollarGuideRoutes`, and a `DdGuideVaultLooks` section that reuses `DdVaultDoor` in each metal.
- **Text only**: no change to minting, pricing, locking, redeeming or storage (FR-013).

Two places where the spec doesn't match the code:

- **The badge shows even when the amount field is empty** (as Bronze, at $0). The spec's edge case assumed there was no badge then. The note follows the badge, so it shows whenever the Amount step does. See [research.md](research.md) R7. The spec's edge case is corrected to match.
- **The guide's mint demonstration shows no vault badge.** FR-007 ("wherever it shows the badge") therefore adds nothing to it. See R8.

## Technical Context

**Language/Version**: C# / .NET 10 (`net10.0`), Blazor WebAssembly PWA, Razor components, CSS (Tailwind build plus `wwwroot/css/app.css`)

**Primary Dependencies**: existing only: `LocalizationService`, `DdVaultText`, `DdVaultDoor`, `DigiDollarGuideRoutes`, `UnlockGate.SafeReturnPath`, the Help page's topic list. No new packages.

**Storage**: none. The note is always shown and nothing is remembered (FR-001).

**Testing**: xUnit in `tests/DigiByte.Wallet.Tests`:
- `VaultTextTests`: the looks table, its boundaries ($499.99, $500, $999.99, $1,000, $2,499.99, $2,500) and that `Tier()` agrees with it.
- `GuideRoutesTests`: `?ch=vault&step=looks` parses and builds, and `ForVaultLooks(from)` keeps a safe return path.
- `LocaleParityTests`: the new keys exist in English and Spanish.
- A Help search test: "tier", "bronze", "silver", "gold" and "obsidian" each find the new question (SC-004).

Visuals, screen reader behaviour and the 360 px layout are checked by hand in [quickstart.md](quickstart.md).

**Target Platform**: modern mobile and desktop browsers, installed or in-browser PWA; works offline.

**Project Type**: web application (static Blazor WASM client); no backend change.

**Performance Goals**: none beyond today's. The sheet opens instantly because it is local content only.

**Constraints**:
- On a 360 px wide phone, the note must not push the amount field or the Next button off the first screen.
- English and Spanish.
- No network request.
- No new word "tier" in new text, except once in the Help question so search finds it (R6).

**Scale/Scope**:
- **New**: 4 components (`DdVaultLookNote`, `DdVaultLooksSheet`, `DdVaultLooksList`, `DdGuideVaultLooks`).
- **Touched**: 2 services (`DdVaultText`, `DigiDollarGuideRoutes`), 4 existing files (`DigiDollarMint.razor`, `DigiDollarVault.razor`, `DigiDollarGuide.razor`, `DdGuideCalculator.razor`), the Help topic list in `Help.razor`, and `docs/UI_STYLE.md`.
- **Text**: about 20 new locale keys per language.

## Constitution Check

*GATE: Must pass before Phase 0 research. Re-check after Phase 1 design.*

| Principle | Applies? | Status |
|---|---|---|
| I. Self-custody is non-negotiable | No keys, signing or custody touched | Pass |
| II. In-browser cryptography | No crypto touched | Pass |
| III. Test-first for crypto & wallet logic | No change to `DigiByte.Crypto` or `DigiByte.Wallet`. The logic that is added (looks table, guide route, Help search) is unit-tested in `tests/DigiByte.Wallet.Tests`, the same as spec 040 | Pass |
| IV. Boundary discipline | Everything stays in `DigiByte.Web`. The look is a display concept owned there (`DdVaultText`), not consensus, so it doesn't belong in `DigiByte.Crypto` | Pass |
| V. Resilience & graceful degradation | No backend dependency. The sheet, guide section and Help question are local and work offline | Pass |
| Workflow: Conventional Commits, build + test | `feat(web): …`; `dotnet build` and `dotnet test tests/DigiByte.Wallet.Tests` | Pass |
| Workflow: documentation | `docs/UI_STYLE.md` already describes the metal styles; it gets one line saying the looks are explained by the note and sheet, and are display only | Pass |

No violations, so Complexity Tracking is empty.

**Re-check after Phase 1**: Pass. The design adds no project reference, storage, network call or crypto path.

## Project Structure

### Documentation (this feature)

```text
specs/041-vault-tier-disclaimer/
├── plan.md              # This file
├── research.md          # Phase 0: decisions R1–R9
├── data-model.md        # Phase 1: vault look table, guide link, locale keys
├── quickstart.md        # Phase 1: how to check it by hand and with tests
├── contracts/
│   ├── ui-vault-look-note.md   # Note, More button and sheet: placement, text, accessibility
│   └── guide-route-looks.md    # ?ch=vault&step=looks, and the Help question's link
├── checklists/requirements.md
└── tasks.md             # Phase 2 (/speckit-tasks)
```

### Source Code (repository root)

```text
src/DigiByte.Web/
├── Services/
│   ├── DdVaultText.cs                 # + Looks table (tier, start cents); Tier() reads it
│   └── DigiDollarGuideRoutes.cs       # + Vault chapter step "looks"; ForVaultLooks(from)
├── Components/DigiDollar/
│   ├── DdVaultLookNote.razor          # NEW: fixed one-line note + "More" button (opens the sheet)
│   ├── DdVaultLooksSheet.razor        # NEW: bottom sheet: four looks, four facts, guide link
│   ├── DdVaultLooksList.razor         # NEW (added in implementation): the four rows and four facts, shared by the sheet and the guide section
│   └── Guide/
│       ├── DdGuideVaultLooks.razor    # NEW: "Vault looks" section, doors in each metal, Target-highlight
│       └── DdGuideCalculator.razor    # + one-line cross-note under Lock periods → looks section
├── Pages/
│   ├── DigiDollarMint.razor           # Amount step: note under the badge; badge aria-describedby the note
│   ├── DigiDollarVault.razor          # info button next to the look's name → same sheet
│   ├── DigiDollarGuide.razor          # Vault chapter renders the looks section after the timeline
│   └── Help.razor                     # DigiDollar topic: question 5
├── wwwroot/locales/en.json, es.json   # new keys (see data-model.md)
└── wwwroot/css/app.css                # note and sheet table styles (small)

tests/DigiByte.Wallet.Tests/
├── DigiDollarMint/VaultTextTests.cs          # looks table and boundaries
├── DigiDollarGuide/GuideRoutesTests.cs       # vault/looks route
├── DigiDollarGuide/HelpLooksTests.cs         # Help question text: search terms, placeholders, link
└── LocaleParityTests.cs                      # existing parity covers the new keys

docs/UI_STYLE.md                             # one line on the looks being display only
```

**Structure Decision**: a single existing project, `DigiByte.Web`, plus its existing test project. This follows the spec 040 layout.

## Complexity Tracking

None.
