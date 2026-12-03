# Quickstart: validating Seasonal & Holiday Themes

These steps prove each drop works end to end. Dates are faked with the dev-only override from research R7, so the computer's clock never changes.

## Prerequisites

- A Debug build of `DigiByte.Web`, started with the `digibyte-web` launch configuration (port 5251).
- A testnet wallet with some funds, plus a second wallet or a faucet to send a payment in.
- Browser devtools available, for emulating reduced motion and checking contrast.

## Unit tests (written first)

```powershell
dotnet test tests/DigiByte.Wallet.Tests --filter "FullyQualifiedName~Season|FullyQualifiedName~BakuOutfit|FullyQualifiedName~MomentLedger|FullyQualifiedName~CountdownTips"
```

Expected: all pass. They cover every season boundary (first day, last day, the day after), the Lunar New Year table, overlaps (13–14 Feb 2029 resolve to Valentine's), DigiByte's age (13 on 2027-01-10), moment limits across a simulated restart and a clock moved back, the guard-pose rule, and the countdown index for 12–25 December.

## Faking a date

Open `http://localhost:5251/?season-date=2026-12-15T10:00`. In Debug builds this sets `dgb-season-date-override`. Clear it with `?season-date=clear`.

## Drop 1: winter theme, switch, Baku outfits, countdown

| # | Steps | Expected |
|---|---|---|
| 1 | Date 2026-12-15. Open Home, Send, Receive, Request, Activity, DigiDollar and Settings, in light and dark | Winter background, snowfall, string lights, frosted card edge, glowing primary buttons. `<html data-season="winter">` is set. Balances and amounts look as they did before the theme (SC-001, SC-003) |
| 2 | Run a contrast check (devtools or axe) on the balance, an amount, an address and a warning | All pass AA (SC-003) |
| 3 | Settings → Appearance → turn Seasonal themes off | Everything goes back to the everyday look in under 1 s, with no reload. The status line says it's off. Reload: still off (SC-002) |
| 4 | Turn it back on | The winter look comes back immediately. The status line reads "Winter Holidays · until 30 Dec" |
| 5 | Date 2026-12-31 with themes on (before Drop 2) or 2026-11-15 | Status line: "No season right now · next: …". No `data-season` |
| 6 | Date 2026-12-15: look at Baku on Welcome, Home (tip), Help (support), an empty Home (no-funds) and a success screen | greeting, idea and celebrating are the costumed renders (Santa hat and coat). support, no-funds and welcome are his everyday poses, with nothing laid on top. The layout doesn't shift, and no hat is clipped |
| 7 | Start revealing the recovery phrase, and trigger a new-address send warning | Baku is in his everyday locked or guard pose, with no costume (SC-009) |
| 8 | In devtools, block `images/seasons/winter/baku-idea.webp` | The idea pose shows everyday, never a blank space or half a costume |
| 9 | Open the recovery phrase, xpub export, the quick-unlock sheet, the confirmation step of Send, DigiDollar Send and Multisig Send, the multisig and PSBT signing steps, the QR scanner, and the QR code on Receive, DigiDollar Receive, a request and an empty Home | No snowfall moves while these steps or QR codes are on screen (FR-011). The background tint may stay. The rest of each page keeps the theme. The Unlock page itself is dressed like any other page |
| 10 | Emulate `prefers-reduced-motion: reduce` | Snow and lights are still. Nothing animates |
| 11 | Switch to another tab for 10 s, then come back | `data-season-paused` is set while hidden and cleared on return |
| 12 | Tap the Home Baku 5 times quickly | A snow-globe flurry plays once, and again only after 10 s |
| 13 | Dates 2026-12-13, 14 and 24 on a funded Home, with Baku at Full | Each day has a different tip, with "12 days to go", "11 days to go" and the final tip. Dismiss one and reload: it stays hidden. Jump from the 14th to the 20th: only the 20th's tip shows |
| 14 | Set Baku to Guardian only or Off, or use an empty wallet | No countdown tip. An empty Home still shows "Get your first DGB" |
| 15 | Switch the language to Spanish | The greeting, tips, Settings labels and season names are in Spanish |
| 16 | Go offline (devtools) and reload | The theme and Baku outfits still show, from the cache |

## Drop 2: holiday moments

| # | Steps | Expected |
|---|---|---|
| 17 | Date 2026-12-24. Send a testnet payment to this wallet | The received toast arrives as a wrapped gift and unwraps to "+N DGB received". A tap skips to the text. Revisiting Home doesn't replay it |
| 18 | Same, but as this wallet's first-ever payment | The spec 025 first-receive celebration shows (with seasonal decoration), not the gift |
| 19 | Date 2026-12-31T23:59:50 with the app open and visible | At midnight the fireworks play for about 3.5 s with "Happy New Year from Baku". Tap or Escape ends them. Reload: no replay (SC-006) |
| 20 | Clear the ledger key, date 2027-01-01T09:00, open the app | The fireworks play once on open. Moving the date back to 2026-12-31T23:59:50 doesn't replay them |
| 21 | Date 2027-01-10, open Home | Banner "DigiByte turns 13 today 🎂", confetti once, Baku in a party hat. A second visit shows the banner without confetti |
| 22 | Repeat 19 and 21 with reduced motion | A still card and a banner with no movement |
| 23 | Repeat 17 with sounds on, then off | A sound plays only when sounds are on |

## January 2027: remaining seasons

| # | Steps | Expected |
|---|---|---|
| 24 | Dates 2027-02-06, 2027-02-12, 2027-02-15, 2027-02-21, 2029-02-13, 2026-10-15 and 2026-11-01 | Lunar New Year (6 Feb), Valentine's (12 Feb, the shorter season wins the overlap), Lunar New Year again (15 Feb), none (21 Feb, after the Lantern Festival), Lunar New Year (13 Feb 2029: New Year's Day beats Valentine's), Halloween (15 Oct), none (1 Nov) (SC-008) |
| 24a | Dates 2027-03-27, 2026-11-08, 2027-10-27, 2026-11-26 and 2030-12-01 | Easter, Diwali, Diwali (inside Halloween, the shorter season wins), Thanksgiving, Thanksgiving (wins 1 December over winter) |
| 24b | Unlock page in Halloween and in winter, light and dark | The season's greeting ("Happy Halloween / Unlock your wallet to continue."); in winter a dusting of snow on each PIN box; the moon and bats fly in front without covering the sponsors pill or the logo |
| 24d | Unlock, Welcome, About and Not Found in winter, New Year 2027, birthday, Lunar New Year, Valentine's and Halloween; Easter, Diwali and Thanksgiving; then New Year 2028 | The DigiByte logo wears the season's costume (Santa hat, "2027" scarf, party hat, Tang cap, top hat, witch hat, bunny ears, a diya with marigolds, a cornucopia) with its ring where the everyday ring is and nothing shifting; the Halloween moon stays clear of the hat. New Year 2028 shows the everyday logo. QR codes and amounts always show the everyday logo |
| 24c | Receive a payment with app sounds on, in a season with a festive notice | The usual chime, then a short seasonal flourish (gift, glitter, envelope, hearts or treat); nothing with sounds off |

## Cleanup

Open `?season-date=clear`, then reset the Seasonal themes switch to on.
