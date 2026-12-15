# UI contract: the guide's mint demonstration takes an amount

Applies to `DdGuideMintDemo` in the guide's Mint chapter (`/help/digidollar?ch=mint`).

## Amount step

- **Field**: a labelled amount field (`dd.mint.amount.label`), numeric keyboard, with the four presets as buttons (`aria-pressed` on the picked one).
- **Untouched**: the field animates "$100" as today, and the player runs normally.
- **First focus, keypress or preset tap**: the player pauses and the field shows the person's value from then on.
- **Valid ($100–$100,000)**: the sample is rebuilt at that amount; every later step uses it.
- **Invalid or empty**: the range line turns red and reads as the reason (`aria-live="polite"`). Next is disabled, the step dots after Amount do nothing, and Play stops at the end of Amount. The figures keep the last valid amount.

## Later steps

- The lock tiles, review pricing, confirm text, sealing door (the amount's look) and done screen use the entered amount at the sample price.
- No tile ever shows "More DGB": the demonstration has no balance (FR-012).

## Controls

- **Replay** and lock-tile picks keep the amount.
- **Back** to Amount shows the entered amount, not the animation.

## Mint for real

- Amount changed and valid: goes to `/digidollar/mint?step=amount&amount=<dollars>`.
- Otherwise: goes to `/digidollar/mint?step=amount`.
- A locked wallet passes through unlock with the address kept. No wallet goes to welcome, as today.

## Unchanged

- The "Demo — nothing is sent" label.
- No service beyond what the guide already injects (`GuideIsolationTests`).
- `DemoMintDisplay` takes only a sample and a culture.
