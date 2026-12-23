# Implementation Plan: Storefront QR Designer

**Branch**: `045-storefront-qr` | **Date**: 2026-12-23 | **Spec**: [spec.md](spec.md)

**Input**: Feature specification from `/specs/045-storefront-qr/spec.md`

## Summary

A "Storefront QR" dashboard section draws a print-true SVG sign (four formats, three styles) whose code links to a new
public store pay page. The pay page creates a normal DigiPay checkout through new anonymous endpoints, off until the
merchant turns it on. See [research.md](research.md).

Addresses of expired, unpaid checkouts are reused near the wallet's gap limit (research R1, approved 2026-12-23; spec
FR-017 and FR-020).

## Technical Context

**Language/Version**: C# / .NET (as `Directory.Build.props`), Blazor Server, a little plain JavaScript

**Primary Dependencies**: ASP.NET Core minimal APIs, EF Core, QRCoder 1.7.0, Tailwind 3; no new packages

**Storage**: PostgreSQL (production), SQLite (development); design choices in browser `localStorage`

**Testing**: `dotnet test` (Pay.Api.Tests, Pay.Web.Tests); `node --test` for the PNG/logo script

**Target Platform**: Current desktop and mobile browsers; API and web on Railway

**Project Type**: Web application (API + server-rendered web)

**Performance Goals**: scan to ready checkout under 30 s; preview updates as the merchant types

**Constraints**: self-hosted assets only; one sheet on A4 and US Letter; one API instance

**Scale/Scope**: 1 dashboard section, 1 public page, 2 public endpoints, 2 new columns

## Constitution Check

| Principle | Before design | After design |
|-----------|---------------|--------------|
| I Self-custody | Pass: only public keys and addresses | Pass |
| II In-browser cryptography | Pass: no signing or secrets | Pass |
| III Test-first for Crypto/Wallet | Not triggered: neither project changes | Pass |
| IV Boundaries | Pass | Pass: all in Pay.Api and Pay.Web |
| V Graceful degradation | Must define | Pass: load-failed, no-rate and DD-unavailable states |
| Address handling | Must validate | Pass: derived server-side from the validated xpub |
| Auth boundary | **Conflict** with 1.2.0: these calls are anonymous | Pass under the 1.3.0 exception (see below) |

## Project Structure

### Documentation (this feature)

```text
specs/045-storefront-qr/
├── plan.md, research.md, data-model.md, quickstart.md
├── contracts/api.md, contracts/ui.md
└── tasks.md            # from /speckit-tasks
```

### Source Code (repository root)

```text
src/DigiByte.Pay.Api/
├── Endpoints/          # PublicEndpoints (pay page, checkouts), StoresEndpoints, PaymentsEndpoints
├── Services/           # new StoreAddressAllocator, StorefrontCheckoutService, StorefrontLimiter; InvoiceMonitor
├── Data/ Migrations/   # PayPageEnabled, ShopperNote
src/DigiByte.Pay.Web/
├── Components/Pages/   # new StorePay.razor (/pay/store/{StoreId}); Dashboard.razor wiring only
├── Components/Shared/  # new StorefrontPanel.razor, StorefrontSign.razor
├── Components/Pages/Merchant/DashboardSections.cs
└── wwwroot/            # storefront.js (PNG, logo, design storage), print styles
tests/DigiByte.Pay.Api.Tests/  tests/DigiByte.Pay.Web.Tests/
docs/ (ARCHITECTURE, PROCESS_FLOWS), in-app /docs page, CHANGELOG.md
```

**Structure Decision**: the existing Pay.Api and Pay.Web pair. New UI goes in its own components because
`Dashboard.razor` is already about 3,000 lines.

## Delivery order

1. Pay page: columns, allocator, endpoints, limits, shopper page (User Story 2).
2. Sign: section, turn on/off, poster, print (User Story 1). Stories 1 and 2 ship together.
3. Formats, styles, logo (User Story 3).
4. PDF hint and PNG (User Story 4).

Before release: set `DigiPay:TrustedClientKey` on both apps. The pull request is security-relevant (new anonymous
endpoints).

## Complexity Tracking

| Violation | Why Needed | Simpler Alternative Rejected Because |
|-----------|------------|-------------------------------------|
| Anonymous endpoint that creates a payment (Auth boundary names only two exceptions) | A shopper scanning a printed sign has no key | A key in Pay.Web would be anonymous in effect and hide it; a static address cannot record payments (spec option B). Guards: off by default, per-store, limits, open cap, moves no funds. Allowed by the constitution 1.3.0 exception, amended before any code. |
