# API contracts

## Public (no sign-in)

### `GET /v1/pay/public/stores/{id}/pay-page`
200: `{ "storeName", "network", "available": true|false, "currency": "PHP", "rateAvailable": true }`.
`available` is false when the page is off or the store has no xpub. 404 for an unknown store. Nothing else about the
store is returned. Rate limit: `checkout-option`.

### `POST /v1/pay/public/stores/{id}/checkouts`
Request: `{ "amount": "250.00", "unit": "PHP" | "DGB", "note": "Table 4" }`. `unit` is the store currency, or `DGB`
when no rate is available.
201: `{ "sessionId" }`; Pay.Web goes to `/pay/{sessionId}`.

| Status | `error` | When |
|--------|---------|------|
| 400 | `invalid_amount` / `out_of_range` / `invalid_unit` / `invalid_note` | input refused; does not count against limits |
| 404 | `not_found` | unknown store |
| 409 | `pay_page_off` | off, or no xpub |
| 429 | `too_many_requests` | visitor or store limit (`Retry-After`) |
| 503 | `busy` | 15 open unpaid checkouts (`Retry-After`) |
| 503 | `no_rate` | no price for the unit |

Visitor address: `X-DigiPay-Client-Address` with `X-DigiPay-Client-Key` (see `Auth/TrustedClient.cs`).

## Merchant (existing bearer auth)

- `PATCH /v1/pay/stores/{id}`: new `payPageEnabled`. 400 `pay_page_needs_xpub` when turning on without an xpub.
  Audit entry on change. POS keys cannot call it.
- Store reads (`/v1/pay/me`, `/v1/pay/stores`): add `payPageEnabled`.
- `GET /v1/pay/sessions`: storefront expired rows left out unless `status=expired`; each row adds `shopperNote`;
  CSV appends a `shopperNote` column after the existing ones.

`GET /v1/pay/sessions/{id}` stays public and returns `shopperNote` only when the request carries a key or sign-in token
of the merchant who owns that checkout (and, for a POS key, of its store).

Webhook payloads do not include `shopperNote`. For a `storefront` checkout, `GET /v1/pay/sessions/{id}` returns the
store's name as `merchantName`, not the merchant's display name.
