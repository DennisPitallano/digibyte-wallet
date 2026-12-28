# Quickstart: check the merchant map

Contracts: [api.md](contracts/api.md), [ui.md](contracts/ui.md). Rules: [data-model.md](data-model.md).

## Before you start

- .NET 10 SDK and Node 22; `npm ci` in `tests/DigiByte.Pay.E2E`.
- The map data is part of the site; nothing to download or set up.
- The dev store is on testnet and can't be published. The tests create a mainnet store with a public test key.
- Set `DigiPay:OperatorAddresses` to your test account's Digi-ID address. Never sign in with a wallet holding real funds for tests.
  The browser tests set this themselves and sign in with throwaway keys.

## Automated checks

Independent; run them at the same time, except Playwright, which builds and starts both apps itself.

```powershell
dotnet test tests/DigiByte.Pay.Api.Tests
```

```powershell
dotnet test tests/DigiByte.Pay.Web.Tests
```

```powershell
npm test --prefix src/DigiByte.Pay.Web
```

```powershell
npm test --prefix tests/DigiByte.Pay.E2E
```

Tests that must exist:

| Proves | How |
|---|---|
| Exact location never leaks (SC-005) | Publish an approximate listing; search every public response, page and audit entry for the exact address and coordinates |
| Browser contacts only DigiPay (FR-037), and OpenFreeMap close up (FR-042) | Playwright fails on any request to another host during a full `/map` journey, and on one to OpenFreeMap from afar or after "Near me". The tests answer for OpenFreeMap themselves |
| "Near me" stays in the browser (FR-003) | With a fake position, no request contains its coordinates, and moving the map sends no request. Opening and reloading a shared link sends no coordinates either |
| Reports don't pile up (FR-025) | The same report twice gives one with a count of 2; a new one is refused at 500 open |
| Hidden stays hidden (FR-026) | Hide, then edit, remove and publish again: never public |
| Closed means closed (FR-039) | Every public route answers 404 before opening, and again after closing |
| Only operators get in (FR-035) | API key of an operator, another merchant and no sign-in all get 404 |
| Lapse and restore (FR-029) | Move the clock 6 and 7 months, with and without a payment |
| Recently paid says nothing more (FR-028) | Mark changes only with the daily job; absent when off |
| Scale (SC-004) | 10,000 made-up listings: filter and move respond within 0.5 s, also on a real phone by hand |
| Groups open wherever they are | Click groups in the middle and near the edge of the globe; each zooms in or opens |
| Costs stay low (FR-040, SC-010) | Measure first and repeat downloads of `/map`, and Pay.Api memory with and without the places list |
| Accessibility (SC-006) | axe on `/map`, card, dialogs, dashboard section and operator page; User Stories 1 and 3 by keyboard only |

## By hand

1. **Publish**: as a merchant with a mainnet store, add an address, move the pin, preview, publish. Expect "will appear when the map
   opens", and "not available" at `/map` signed out.
2. **Open**: as an operator, look the listing over and open the map. Signed out, find it by town, by "Near me" and by zooming.
3. **Approximate**: switch to approximate area. Expect a soft circle and the area name within 5 minutes.
4. **Filters**: combine three, copy the address, open it on a phone. Expect the same view.
5. **Fake listing**: report it signed out, hide it as operator. Expect it gone within 5 minutes, and the reason in the dashboard.
6. **Suggest**: send one without a link (refused), then with one. Find its address, place the pin and approve it. Expect a diamond pin and the community note.
7. **Outages**: stop Pay.Api and reload `/map`; then block the borders file in the browser. Expect the two messages in ui.md. Check that a normal
   checkout still works in the second case.
8. **Motion**: turn on reduced motion. Expect a still globe and "Surprise me" jumping.
9. **Time it**: a first-time person finds a store in a named town and opens directions (30 s), and a merchant publishes (2 min).

## Results (T082, 2026-12-27)

On a Windows PC with Microsoft Edge, with everything of Phases 1 to 9 built:

| Checks | Result |
|---|---|
| API | 534 passed |
| Website | 576 passed |
| Scripts | 150 passed. Next to the other suites the 10,000-place speed test failed once; on a quiet computer it passed |
| Browser | 32 passed, 16 of them about the map |
| API tests about public answers, suggestions, reviewing places and the daily run, on Postgres 16 | 72 passed |

Every row of "Tests that must exist" has its tests. Filtering 10,000 places took 41 to 70 ms. Downloads and memory: [research.md](research.md) R19.

| By hand | Covered by browser tests | Left for the maintainer |
|---|---|---|
| 1 Publish, 2 Open, 4 Filters, 5 Fake listing, 6 Suggest, 8 Motion | Yes, on a simulated phone where it matters | A look on a real phone |
| 3 Approximate | Choosing it, and the public card without the address | That the soft circle looks right |
| 7 Outages | Both messages | A normal checkout while the borders file is blocked |
| 9 Time it | No | With a first-time person (T085) |

Never measured: a real phone (T049, T055).
