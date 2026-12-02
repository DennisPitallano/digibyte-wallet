# Contract: Season Runtime

How the app applies a season: the C# service, the attributes on `<html>`, the JS interop and the storage keys. Components and CSS rely only on what is listed here.

## `SeasonalThemeService` (scoped, registered in `Program.cs`)

```csharp
public sealed class SeasonalThemeService
{
    bool Enabled { get; }                     // the user's switch (default true)
    Season? Active { get; }                   // null when off or no season today
    Season? Next { get; }                     // for the Settings status line
    DateTime Now { get; }                     // local now (with the dev-only override, research R7)
    bool IsGiftDay { get; }                   // Active is winter and the date is 24 or 25 Dec
    event Action? OnChanged;

    Task InitializeAsync();                   // read preference, resolve, apply; idempotent
    Task SetEnabledAsync(bool enabled);       // persist and apply immediately (FR-006)
    Task RefreshAsync();                      // re-resolve (called on visible and at midnight)
    bool TryClaimMoment(string key);          // MomentLedger: true once per key, then false
    string? HomeNoteId { get; }               // seasonal Baku note id for Home today, or null
}
```

Rules:
- Never throws to callers. A storage or JS failure leaves the defaults in place (on, nothing applied yet).
- `OnChanged` fires only when `Enabled`, `Active` or the registered notes actually change.
- `HomeNoteId` is null unless `Enabled`, `Active` is not null and `BakuService.Mode == Full`. On 13–24 December it returns the countdown id, otherwise the season greeting id if one has not been dismissed.

## `<html>` attributes (set only through `seasonManager`)

| Attribute | Values | Meaning |
|---|---|---|
| `data-season` | Season id, or absent | Which season's look applies. Absent means the everyday look (FR-003) |
| `data-season-paused` | Present or absent | The page is hidden: animations are paused (FR-014) |
| `data-season-calm` | Present or absent | A `<CalmScreen/>` is mounted: the moving layer is hidden (FR-011) |
| `data-season-still` | Present or absent | Low-power device: use the still version |

Reduced motion comes from the CSS media query, not from an attribute.

## JS interop (`wwwroot/js/theme.js` → `window.seasonManager`)

| Function | Called by | Behaviour |
|---|---|---|
| `apply(id)` | Service | Sets or removes `data-season` and writes `dgb-season-last` |
| `calm(on)` | `CalmScreen` | Reference-counted. Sets `data-season-calm` while the count is above 0 |
| `armMidnight(dotnetRef)` | Service | One `setTimeout` to the next local midnight, which calls `OnMidnight` and re-arms. Also calls `OnVisible` on `visibilitychange` to visible, and sets or clears `data-season-paused` |
| `reducedMotion()` | Moment components | Returns `matchMedia('(prefers-reduced-motion: reduce)').matches` |
| boot (no call) | `theme.js` load | Re-applies `dgb-season-last` if `dgb-seasonal` isn't `"off"`, and sets `data-season-still` on low-power devices |

## Storage keys (`localStorage`)

| Key | Owner | Contents |
|---|---|---|
| `dgb-seasonal` | Service | `"on"` or `"off"` |
| `dgb-season-last` | `seasonManager` | Last applied season id, or `""` |
| `dgb-season-moments` | `MomentLedger` | JSON `{ "newyear:2027": "2027-01-01T00:00:02+08:00", "lunar:2027": "…", … }` (keys from `SeasonMoments.Due`) |
| `dgb-season-date-override` | Dev only | ISO local date-time used as "now" in Debug builds |

## CSS contract (`wwwroot/css/seasons.css`)

- Season rules only use selectors under `html[data-season="…"]`, so removing the attribute restores the everyday look.
- Season rules may set only these tokens: `--season-bg`, `--season-card-edge`, `--season-cta-glow`, `--season-nav-accent`, and the call-to-action dressing `--season-cta-deco` / `--season-cta-deco-disc` (each with `-pos`, `-size` and `-repeat` lists, layered over the brand blue of `.btn-primary` and the Scan disc). They may also style `.season-backdrop *`, `.season-moment *`, `.baku-image *` and the call-to-action toppers: `.btn-primary::after`, `.nav-float-scan-disc::after`, and `.btn-primary::before` only while the button is not loading (the spinner owns it then). Winter also uses `.nav-float::before` (snow on the nav bar), `--season-card-edge-h` / `--season-card-edge-shadow` for the card's drift, and two tap touches in `theme.js` (a snow puff on a dressed button, a swing-and-flash on a Christmas light tapped where there is no control); both are visual only, never change the tap, and are skipped under reduced motion, on low-power devices and on calm screens. Scenery taps in the other seasons (a bat darts off, a heart pops, a lantern swings) run through the Web Animations API on the individual `translate` / `scale` / `rotate` properties, so they layer over the CSS loops without restarting them; same guards as winter. `seasonManager.BAR` gives each season's title-bar colour (light, dark) for `meta[name=theme-color]`, and `data-season-still` is also set while the battery is at or below 20 % and not charging. `seasonManager.isCalm()` tells `SeasonMomentHost` to hold a moment while a calm screen is open. On DigiByte's birthday a candle stands on the Scan disc (`::after`). At Halloween the Scan disc itself becomes a pumpkin (deep orange, white icon above 4.5:1) with a candle glow on `.nav-float-scan-disc::before`; a calm screen restores the brand blue. Winter also dresses the PIN boxes (`.pin-box`) with a snow cap through `background-image` only, never on a calm screen. Halloween's moon and bats sit in a second backdrop layer, `.season-backdrop.season-front` (z-index 25, still `pointer-events: none`), so they fly in front of the page; where the sponsors pill (`.sponsors-pill`) is on the page, the moon moves to stay clear of it. Seasons may also set `--season-shimmer` / `--season-shimmer-dark` (the `.skeleton` glint) and `--season-grip` (the bottom-sheet grab bar, `.more-sheet-grip` and `.sheet-grip`; a calm screen keeps the everyday grip).
- The call to action keeps the brand blue (red already means danger). Decoration sits at the ends, corners and top edge, so white on the label keeps at least 4.5:1. Under `[data-season-calm]` the dressing is removed entirely: a confirmation or a secret shows a plain button.
- They MUST NOT change `color`, `font-*` or `opacity` on any text, input, QR or alert element.
- Every `@keyframes` used by a season MUST be disabled under `@media (prefers-reduced-motion: reduce)`, `[data-season-paused]`, `[data-season-calm]` and `[data-season-still]`.

## Locale keys (`en.json` and `es.json`)

`season.{id}.name`, `season.{id}.greeting.title`, `season.{id}.greeting.body`, `season.countdown.title` ("{0} days to go"), `season.countdown.last` ("Tomorrow!" or similar), `season.countdown.tip1` to `tip12`, `season.birthday.banner` ("DigiByte turns {0} today"), `season.newyear.title`, `settings.seasonal`, `settings.seasonal.hint_active` ("{0} · until {1}"), `settings.seasonal.hint_next` ("No season right now · next: {0} on {1}"), `settings.seasonal.hint_off`.
