# Data Model: Storefront QR

## Database changes (one migration, plus the SQLite shims in `Program.cs`)

| Entity | Field | Type | Rules |
|--------|-------|------|-------|
| `PayStore` | `PayPageEnabled` | bool, default false | Can be true only while `Xpub` is set. Changing the receive setting away from an xpub sets it false. |
| `PaySession` | `ShopperNote` | string(60), null | Trimmed, control characters removed. Returned only to the authenticated merchant; never in the payment URI, public reads or webhooks. |
| `PaySession` | `Source` | existing | New value `storefront`. |

No new tables. Index: `Sessions (StoreId, Source, Status, ExpiresAt)` for the open-count and reuse queries.

## Storefront checkout rules

| Rule | Value |
|------|-------|
| Eligible store | has `Xpub` and `PayPageEnabled` |
| Open unpaid per store | at most 15 (`Source = storefront`, `Pending`) |
| Expiry | 10 minutes |
| New checkouts | 5/min per visitor, 20/min per store |
| Unused-index run | 15, then reuse (research R1) |

A checkout's **DGB address** is its DGB payment option when it has one (a DigiDollar-paid checkout stores the
DigiDollar address on the session), otherwise its own address. A checkout is considered only if its DGB address matches
the one the **current xpub** gives for its index.

Highest paid index = the highest index, over every considered checkout from **any source**, that received DGB.

Unused run = distinct DGB addresses of considered **storefront** checkouts above that index that have not received DGB.

Reusable: the checkout is `Expired` or `Voided` without payment, or was paid in DigiDollar and its 3-day watch has
ended; no open checkout uses the address; and the block explorer answers that the address has **no transactions**. Candidates are tried oldest expiry first, at most 3 per request, within 3 seconds in all; if the explorer can't answer
in that time, don't reuse. When the unused run is 15 or more and nothing is reusable,
take a new address.

## States

Unchanged: `Pending → Seen → Paid → Confirmed`, `Underpaid`, `Voided`, `Refunded`, `Expired` (late payment returns it).

Visibility: `storefront` + `Expired` is hidden from default lists, counts, CSV and analytics.

## Storefront design (browser only, `localStorage["digipay.storefront.{storeId}"]`)

| Field | Values | Default |
|-------|--------|---------|
| `format` | poster, card, tent, stickers | poster |
| `style` | classic, bold, ink-saver | classic |
| `accent` | `#rrggbb` | DigiByte blue |
| `headline` | up to 40 characters | "Pay with DigiByte" |
| `message` | up to 90 characters | empty |
| `paper` | a4, letter | a4, or letter for USD stores |
| `logo` | data URL or null | null |
| `qrLogo` | digibyte, mine, none | digibyte; `mine` draws DigiByte's when there is no `logo` |
| `border` | none, line, rounded, double, corners | none |

Unknown or damaged values fall back to the default. Accent never colours the QR modules or their background.

The logo in the QR code sits on a white plate over whole modules, at most 22% of the code's width (about 5% of its
area; level H rebuilds up to 30%).
