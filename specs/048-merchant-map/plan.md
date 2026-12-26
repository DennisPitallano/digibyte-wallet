# Implementation Plan: DigiPay Merchant Map

**Branch**: `feature/merchant-map` | **Date**: 2026-12-27 | **Spec**: [spec.md](spec.md)

**Input**: Feature specification from `/specs/048-merchant-map/spec.md`

## Summary

A public `/map` page shows DigiPay stores and approved community places on a globe that flattens into a map. Merchants publish
from a new dashboard section; named operators review from a private page and decide when the map opens. The world map is a light
one built into the site, and the visitor's position stays in the browser. Reasons are in [research.md](research.md).

## Technical Context

**Language/Version**: C# / .NET 10, Blazor Server; plain JavaScript modules for the map

**Primary Dependencies**: existing ASP.NET Core minimal APIs, EF Core, Tailwind 3. New in the product: `maplibre-gl` 6.23.1
only (copied in, self-hosted). The browser tests may add one signing library, never shipped

**Storage**: PostgreSQL (production), SQLite (development). Map data (about 1 MB compressed) ships with the site; no extra storage

**Testing**: `dotnet test` (Pay.Api.Tests, Pay.Web.Tests), `node --test` for map logic, Playwright for journeys and accessibility

**Target Platform**: Current desktop and mobile browsers; API and web on Railway

**Project Type**: Web application (API + server-rendered web)

**Performance Goals**: stores visible within 3 s on an ordinary phone; filters and moves respond within 0.5 s with 10,000 listings

**Constraints**: no new hosted service, storage or paid service (FR-040); at most 2 MB on a first visit; browsers contact only
DigiPay; the visitor's position is never sent; one API instance; everything self-hosted

**Scale/Scope**: 1 public page, 1 dashboard section, 1 operator page, 5 new tables

## Constitution Check

| Principle | Before design | After design |
|-----------|---------------|--------------|
| I Self-custody | Pass: no keys involved | Pass |
| II In-browser cryptography / intake relay | **Conflict**: submissions kept in DigiPay, not a repository | Pass under 1.4.0 (see below) |
| III Test-first for Crypto/Wallet | Not triggered | Pass: neither project changes |
| IV Boundaries | Pass | Pass: all in Pay.Api and Pay.Web, no new references between projects |
| V Graceful degradation | Must define | Pass: list without WebGL; hand-placed pins without lookup; retry without data. Payments never depend on it |
| Content security | Pass | Pass: self-hosted; the wallet's CSP is untouched |
| Secret hygiene | Pass | Pass: no new secrets |
| Auth boundary | **Conflict**: anonymous suggestions and reports outside the named exception | Pass under 1.4.0 |

**Gate**: passed. The two conflicts share one cause, settled by constitution 1.4.0 (approved 2026-12-27, see
[research.md](research.md) R11). The amendment must be merged before, or together with, any code for suggestions or reports.

## Project Structure

### Documentation (this feature)

```text
specs/048-merchant-map/
├── plan.md, research.md, data-model.md, quickstart.md
├── contracts/api.md, contracts/ui.md
├── checklists/requirements.md
└── tasks.md            # from /speckit-tasks
```

### Source Code (repository root)

```text
src/DigiByte.Pay.Api/
├── Auth/               # new OperatorGate
├── Data/ Migrations/   # MapListing, MapPlace, MapReport, MapOperatorAction, MapSettings; AddMerchantMap
│                       # plus the SQLite CREATE TABLE shims in Program.cs, as earlier features did
├── Endpoints/          # new MapPublicEndpoints, MapListingEndpoints, MapOperatorEndpoints; StoresEndpoints (delete)
├── Services/Map/       # MapSnapshot, MapListingRules, AreaGrid, PlaceIndex, AddressLookup, MapDailyJob
└── Resources/          # places data (GeoNames)
src/DigiByte.Pay.Web/
├── Components/Pages/   # new MerchantMap.razor (/map), MapOperator.razor (/operator/map); Dashboard.razor wiring only
├── Components/Shared/  # new MapListingPanel.razor; SiteNav, Home, App.razor (public page list)
├── Components/Pages/Merchant/DashboardSections.cs
├── MapEndpoints.cs     # same-origin pass-through for listing data, search and submissions
└── wwwroot/            # js/map/*.js, css/digipay-map.css, lib/map/ (vendored), data/map/ (borders, town names)
scripts/map/            # build the borders and town-name data
tests/DigiByte.Pay.Api.Tests/  tests/DigiByte.Pay.Web.Tests/  tests/DigiByte.Pay.E2E/  src/DigiByte.Pay.Web/tests/js/
docs/ (ARCHITECTURE, PROCESS_FLOWS, new MERCHANT_MAP.md runbook), in-app /docs page, CHANGELOG.md, railway.toml
```

**Structure Decision**: the existing Pay.Api and Pay.Web pair. New UI goes in its own components because `Dashboard.razor` is
already about 3,000 lines.

## Delivery order

Merging to main deploys, so the map stays closed (FR-039) until the operator opens it. Each step can be merged alone, and its
pull request updates the docs for what it changes, as the constitution requires.

1. **Listings and operator basics**: tables, operator gate, merchant section with pin picker, review and hide, open/close switch
   (User Story 2, FR-026, FR-035, FR-038, FR-039). The fake-listing guard exists before anything can be public.
2. **Public map**: borders and town names, `/map`, search, "Near me", cards, list (User Story 1).
3. **Filters and shareable links** (User Story 3).
4. **Trust**: recently-paid mark, reconfirming, lapsing, and visitor reports (User Story 4), allowed by constitution 1.4.0.
5. **Community suggestions**, allowed by constitution 1.4.0 (User Story 5).
6. **Globe opening motion, "Surprise me", "New"** (User Story 6).

Open the map after step 5. Never before step 4: without reports, visitors cannot flag a fake listing.

**Set up by hand when step 1 goes live**, so the operator can review from the first listing: set `DigiPay:OperatorAddresses` on Pay.Api; confirm
`DigiPay:TrustedClientKey` is set on both apps, or all visitors share one limit.

The pull requests for steps 1, 2, 4 and 5 are security-relevant (operator access, new public endpoints, anonymous reports, anonymous
suggestions). Each is reviewed for security and flagged in its description before it is merged.

## Risks

| Risk | Answer |
|------|--------|
| Without streets, merchants misplace pins | Address lookup places the pin; a link shows the spot on OpenStreetMap; visitors can report "wrong place" |
| A fake listing with a payment link stays up until reviewed | "Not verified" note, operator queue, reports. The spec accepts the remaining window |
| A merchant with a hidden listing publishes from another store | It goes live, and the queue flags that the account has a hidden listing |
| Exact home address leaks | Public code reads only public fields; a test searches every public response for the exact values |
| Slow on ordinary phones | Tested on a desktop PC only so far (research R2). Time loading and moving with 10,000 pins on a real phone in step 2, before building filters |
| Hosting cost creeps up | FR-040 and SC-010; download size and API memory are measured in step 2 and before opening |

## Complexity Tracking

| Violation | Why Needed | Simpler Alternative Rejected Because |
|-----------|------------|-------------------------------------|
| Public submissions kept in DigiPay, anonymously (Principle II, Auth boundary) | Suggestions and reports come from people without accounts, and hold proof links and removal requests that must stay private | GitHub items would be public; requiring sign-in would stop most visitors reporting a fake. Allowed by constitution 1.4.0, amended before any code |
