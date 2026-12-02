# Data Model: Seasonal & Holiday Themes

**Feature**: [spec.md](spec.md) | **Plan**: [plan.md](plan.md)

Everything here lives on the device: code constants and three `localStorage` keys. There is no server data and nothing secret.

## Season (code constant, `SeasonCalendar`)

| Field | Type | Rules |
|---|---|---|
| `Id` | string | `winter`, `newyear`, `birthday`, `lunar`, `valentine`, `halloween`. Used in `data-season`, art folders and locale keys |
| `NameKey` | string | Locale key, for example `season.winter.name` ("Winter Holidays" / "Fiestas de invierno") |
| `Span` | `(MonthDay start, MonthDay end)` or `YearTable` | The end is inclusive. A span can cross the new year (New Year is 31 Dec – 2 Jan). `lunar` uses the Lunar New Year table plus 6 days |
| `Order` | int | Tie-breaker when seasons overlap. A lower value wins: birthday 0, newyear 1, valentine 2, lunar 3, halloween 4, winter 5 |
| `Outfit` | `BakuOutfit` | Required (FR-015) |
| `Drop` | 1, 2 or 3 | Which release brings it. Only for tracking; it has no effect while the app runs |

| Season | Span | Drop |
|---|---|---|
| winter | 1 Dec – 30 Dec | 1 |
| newyear | 31 Dec – 2 Jan | 2 |
| birthday | 10 Jan – 10 Jan | 2 |
| lunar | table day + 6 days | 3 |
| valentine | 12 Feb – 14 Feb | 3 |
| halloween | 25 Oct – 31 Oct | 3 |

**Resolution**: `Resolve(today)` returns every season whose span contains `today`, then takes the one with the shortest span, then the lowest `Order`. It returns null when none match. `Next(today)` returns the soonest season that starts after `today`, used for the Settings status line (FR-007).

## BakuOutfit

| Field | Type | Rules |
|---|---|---|
| `FullPoses` | set of pose ids | Exactly `greeting`, `idea` and `celebrating` (FR-015a) |
| `Layers` | list of `OutfitLayer` | 1–2 layers, for example `beanie` and `scarf` (winter) |
| `OutfitLayer.Image` | path | `images/seasons/{season}/layer-{name}.webp` |
| `OutfitLayer.Placements` | map of pose id → `OverlayPlacement` | Must cover `welcome`, `thinking`, `approve`, `open-arms`, `no-funds` and `support` (FR-015a). A pose with no placement is shown everyday |
| `OverlayPlacement` | `(double XPct, double YPct, double WidthPct, double RotateDeg)` | Measured on the pose canvas. All values from 0–100, rotation from -45 to 45 |

**Guard poses** (`BakuCatalog.GuardPoses`): `guard`, `protective`, `locked` and `error`. These are never costumed (FR-015c).

## BakuLook (computed by `BakuOutfitResolver`)

| Case | When | Rendered as |
|---|---|---|
| `Everyday(path)` | Seasons off, no active season, a guard pose, a pose with no outfit, `ForceEveryday`, or a load error | `images/mascot/poses/{pose}.webp` |
| `Full(path)` | The pose is in `FullPoses` | `images/seasons/{season}/baku-{pose}.webp` |
| `Overlay(base, layers)` | The pose has placements in the season's layers | The everyday pose, with each layer absolutely positioned on top |

## Seasonal Preference (`localStorage["dgb-seasonal"]`)

- The value is `"on"` or `"off"`. Missing, unreadable or any other value means **on** (FR-005).
- Written only by the Settings switch. Read once at start by `SeasonalThemeService.InitializeAsync`.

## Last Applied Season (`localStorage["dgb-season-last"]`)

- A season id or `""`. Written whenever the service applies a season. `theme.js` reads it at boot to avoid the flash (research R1). It is never used for decisions.

## Moment Record (`localStorage["dgb-season-moments"]`)

A JSON object of moment key → ISO-8601 time it played.

| Key pattern | Limit | Written when |
|---|---|---|
| `newyear:{yyyy}` | Once per year | The fireworks (or the still card) is shown |
| `birthday:{yyyy}` | Once per year | The birthday confetti plays on Home |

- On load, keys whose year is before the current year are removed.
- Unparseable JSON is treated as empty. If storage is blocked, an in-memory map is used for the session.
- Not stored, and why:
  - Gift unwraps: limited to once per payment by the existing `IncomingPaymentAnnouncer`.
  - Snow globe: user-triggered, with a 10 s cooldown in memory.
  - Seasonal notes: dismissal goes through `dgb-baku-dismissed`.

## Holiday Moment (code constant)

| Id | Season | Trigger | Limit | Still version (reduced motion) |
|---|---|---|---|---|
| `gift` | winter, on 24–25 Dec | A new incoming payment is announced | Once per payment | The gift box shown already open, then the text |
| `fireworks` | newyear | Local midnight into 1 Jan while visible, or the first open or return on 1 Jan | Once per year | A still card that closes itself after 3 s |
| `birthday` | birthday | Home is opened on 10 Jan | Banner all day; confetti once per year | Banner without confetti |
| `snowglobe` | winter | 5 taps on Baku within 3 s | 10 s cooldown | A still frost sparkle, or nothing |
| `countdown` | winter, 13–24 Dec | Home is opened with Baku at Full | One tip per day, dismissible | Static (it's text) |

## Seasonal Baku Note (runtime `BakuMessage`, registered with `BakuService`)

| Field | Value |
|---|---|
| `Id` | `season.greeting.{season}.{yyyy}` or `season.countdown.{yyyy-MM-dd}` |
| `Severity` | `Tip` (always lower than any Warning or Critical) |
| `PoseId` | `greeting` for greetings, `idea` for countdown tips (both full costumed poses) |
| `Title` / `Body` | Localized, re-registered when the language changes |

**Countdown tips** (English source text; locale keys `season.countdown.tip1` to `tip12`. Spanish is translated in the same pull request):

| Date | Days to go | Tip |
|---|---|---|
| 13 Dec | 12 | Nobody from support will ever ask for your recovery phrase. |
| 14 Dec | 11 | Gift-card scams spike in December. Real sellers don't ask you to pay in DGB for gift cards. |
| 15 Dec | 10 | Double-check the first and last characters of every address before you send. |
| 16 Dec | 9 | Travelling? Make sure your recovery phrase is backed up safely at home first. |
| 17 Dec | 8 | A "too good to be true" holiday giveaway that asks you to send DGB first is a scam. |
| 18 Dec | 7 | Use a PIN or password nobody can guess. Birthdays aren't safe. |
| 19 Dec | 6 | Only install this wallet from its official site or store listing. |
| 20 Dec | 5 | Sending a gift in DGB? Send a small test amount first. |
| 21 Dec | 4 | Never type your recovery phrase into a website or a chat. |
| 22 Dec | 3 | Lock your wallet before you hand your phone to someone. |
| 23 Dec | 2 | Screenshots of your recovery phrase can leak through cloud backups. Write it on paper. |
| 24 Dec | 1 | You made it! Your wallet is yours alone. Happy holidays from Baku. |

`CountdownTips.For(date)` returns `(index 1–12, daysToGo)` for 13–24 December, and null otherwise. Missed days are never shown later (Story 5, scenario 2).

## State transitions

```text
SeasonalThemeService
  Init ──► read preference ──► resolve(today) ──► Apply(seasonId | none)
  Toggle(off) ──► Apply(none)          (immediate; FR-006)
  Toggle(on)  ──► resolve(today) ──► Apply(...)
  Visible / midnight timer ──► resolve(today) ──► Apply if changed ──► maybe trigger fireworks
Apply(x): set data-season (or remove), write dgb-season-last, re-register Baku notes, raise OnChanged
```
