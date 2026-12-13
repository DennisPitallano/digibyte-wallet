# Research: Vault Tier Disclaimer

Phase 0 for [plan.md](plan.md). Nothing in the Technical Context was left as NEEDS CLARIFICATION. These are the design decisions, made after reading the current code.

## R1. How the "More" explanation opens

- **Decision**: a bottom sheet (`DdVaultLooksSheet`) built on the existing sheet pattern (`LabsSheet`):
  - overlay, a dialog with `role="dialog"`, `aria-modal` and a title, a close button, and closing with Escape or a tap outside;
  - focus returns to the button that opened it.
- **Rationale**: it opens over the Mint screen, so the amount and quote stay exactly as they were (FR-002, SC-003). The same component serves the vault detail screen (FR-014). It needs no route, so there is no history entry to undo.
- **Alternatives considered**:
  - An inline expanding panel. It pushes the amount field and Next button down on a 360 px phone, and doesn't fit the vault detail hero.
  - Going straight to the guide. The user leaves the Mint screen, and the spec asks for an explanation "without leaving the Mint screen".

## R2. One source for the amounts

- **Decision**: replace the `switch` in `DdVaultText.Tier(long)` with an ordered table, `DdVaultText.Looks`. It holds Bronze from 0, Silver from 50,000, Gold from 100,000 and Obsidian from 250,000 cents. `Tier()` picks the last entry whose start is at or below the amount. The sheet, the guide section and the Help answer format their amounts from the same table.
- **Rationale**: FR-009 and SC-005. One change to the table moves the badge and all three explanations together.
- **Alternatives considered**: writing the amounts into the locale strings. They would drift the first time a threshold moves.

## R3. The Help answer's amounts

- **Decision**: the Help answer key takes placeholders (`{0}` to `{2}` for the Silver, Gold and Obsidian starting amounts). `Help.razor` fills them from `DdVaultText.Looks` and formats them in the current culture.
- **Rationale**: keeps FR-009 true for Help too. `L.T(key, args)` already supports placeholders.
- **Alternatives considered**: a Help-only constant. That would be a second copy of the amounts.

## R4. The guide section and its link

- **Decision**:
  - Add a step to the Vault chapter in `DigiDollarGuideRoutes`: `VaultSteps = ["looks"]`, so `StepsOf(Vault)` returns it and `/help/digidollar?ch=vault&step=looks` parses.
  - Add `ForVaultLooks(string? from)`, which builds that address with a safe return path.
  - Add `DdGuideVaultLooks`, a section with id `dd-guide-vault-looks` and the same `Target` / `is-target` highlight as the calculator's sections. It is rendered after `DdGuideVaultTimeline`.
  - The guide's existing chapter-and-step scroll (`domHelpers.guideGoTo`) brings it into view (FR-006).
- **Rationale**: reuses the spec 040 routing exactly. Back returns to the Mint step, or to the vault, it came from.
- **Alternatives considered**: a `#fragment` anchor. The guide already scrolls by `ch` and `step`, and fragments don't carry the Back target.

## R5. The cross-note under Lock periods

- **Decision**: one line under the Lock periods table, in `DdGuideCalculator`'s `tiers` section: "Lock periods aren't the vault's look (Bronze to Obsidian). That comes from the amount." It links to the looks section in the same page (FR-005).
- **Rationale**: this is the place where the two meanings of "tier" sit closest together.

## R6. Help search versus "avoid the word tier"

- **Problem**: FR-012 says new text avoids "tier" for the looks. FR-008 and SC-004 need a Help search for "tier" to find the question. Help search only matches the question and answer text, and has no hidden keywords.
- **Decision**: the Help question uses the word once, in quotes, as the word people search with: "What do the Bronze, Silver, Gold and Obsidian vault "tiers" mean?" The answer then says they are looks, not tiers or levels. The Spanish question uses «niveles» the same way.
- **Rationale**: the quoted word names the user's own term and corrects it, which is exactly the confusion being removed. This is the only exception to FR-012, and it isn't used anywhere else.
- **Alternatives considered**: adding a hidden keyword field to `HelpItem`. It changes the Help model for one question, and the hidden text would never be seen.

## R7. Is a badge shown when the amount is empty?

- **Finding**: yes. `DdVaultText.Tier(0)` is Bronze, and the Amount step always draws the badge, on the trial too.
- **Decision**: leave the badge as it is (out of scope). The note follows the badge, so it is always shown on the Amount step. The spec's edge case "Amount field empty… no badge, so no note" is corrected to "the Bronze badge and the note show".
- **Rationale**: FR-001 says the note goes wherever the badge shows. Hiding the badge would be a separate design change.

## R8. The guide's mint demonstration

- **Finding**: `DdGuideMintDemo` shows the lock picker and the sealing and done screens, but no vault badge on its amount step.
- **Decision**: no change. FR-007 only applies where the demo shows the badge. If a badge is added to the demo later, it must use `DdVaultLookNote` (recorded in the contract).

## R9. Accessibility and layout

- **Decision**:
  - The note is a `<p id="dd-look-note">` directly under the badge row, and the badge carries `aria-describedby="dd-look-note"`, so the note is read with the badge (FR-011).
  - "More" is a real `<button>` with an `aria-label` ("More about vault looks"), so it can be reached by keyboard.
  - The vault detail info button uses the existing `info` icon at 44×44 px, with the same label.
  - The note is `text-xs` on one or two lines. On 360 px it wraps under the badge and adds at most about 32 px of height, which keeps Next above the fold. This is checked in the quickstart.
- **Rationale**: matches the spec 040 patterns (labelled buttons, sheets with dialog semantics).
