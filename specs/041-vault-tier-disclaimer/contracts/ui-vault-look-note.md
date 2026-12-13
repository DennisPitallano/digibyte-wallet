# UI Contract: Vault look note, More button and sheet

## `DdVaultLookNote` (note and More button)

- **Where**: Mint screen, Amount step, directly under the row holding the amount label and the badge. It shows on real mints and on the trial, whenever the badge is drawn (which is always on the Amount step; research R7). Any future screen or demo that draws the vault badge for a mint amount uses this component.
- **Content**: the text of `dd.look.note`, verbatim (FR-001), followed by a text button `dd.look.more` with `aria-label` `dd.look.moreLabel`.
- **Behaviour**:
  - Never dismissible.
  - Its text never changes with the amount (Story 1, scenario 2).
  - Nothing is stored.
  - The button opens `DdVaultLooksSheet`.
- **Accessibility**:
  - The note is `<p id="dd-look-note">`, and the badge has `aria-describedby="dd-look-note"`.
  - The button is reachable by keyboard and has a visible focus ring.
- **Layout**: `text-xs`, at most two lines at 360 px. The amount field and Next button stay on the first screen of a 360×740 viewport.
- **Parameters**: `From` (string), the return path for the guide link: the current Mint URL (`/digidollar/mint?step=amount`, with `trial=1&` for the trial).

## Vault detail info button

- **Where**: `DigiDollarVault.razor`, inline after the look's name (`dd-safe-tier`) in the hero plate.
- **Control**: an icon button (`info` icon, 44×44 px hit area) with `aria-label` `dd.look.moreLabel`. It opens `DdVaultLooksSheet` with `From` set to the vault's own URL.
- **Not added to**: the vault list rows, vault cards on the hub, the redeem screen or the reminder (FR-014).

## `DdVaultLooksSheet`

- **Shape**: a bottom sheet following `LabsSheet`. It has an overlay, `role="dialog"`, `aria-modal="true"`, `aria-labelledby` pointing at its title, a close button (`dd.look.sheet.close`), and it closes on Escape or a tap outside. Focus moves to the title on open and returns to the button that opened it on close.
- **Content, in order**:
  1. Title `dd.look.sheet.title` and lead `dd.look.sheet.lead`.
  2. Four rows, one per entry in `DdVaultText.Looks`: a small `DdVaultDoor` in that metal (decorative, `aria-hidden`), the metal name (`DdVaultText.MetalName`), and the range. Bronze uses `dd.look.row.bronze` with Silver's start; the others use `dd.look.row.from` with their own start. Amounts are formatted as whole dollars in the current culture.
  3. Four facts: `dd.look.fact.lock`, `.terms`, `.chain`, `.perks`.
  4. A link, `dd.look.sheet.guide`, to `DigiDollarGuideRoutes.ForVaultLooks(From)`.
- **Must not**: rank the looks (no "better", "premium", "rare" or arrows), or use the word "tier" (FR-012).
- **State**: opening and closing it changes nothing on the page underneath (the amount, quote and step stay).
