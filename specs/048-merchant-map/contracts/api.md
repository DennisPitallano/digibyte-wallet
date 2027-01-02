# API contracts

Field rules are in [data-model.md](../data-model.md). Errors are `{ "error": "<code>" }`, plus `field` for invalid input.

## Public, on Pay.Api (no sign-in)

While the map is closed the routes for listings and reports answer 404 `map_closed`, except for a signed-in operator. `status`, `places`
and `suggestions` always work: they say nothing about what is on the map.

### `GET /v1/pay/public/map/status`
`{ "open": true|false }`, nothing else. Pay.Web keeps the answer for a minute and uses it for the menu and home links. If it can't
be read, the links are left out.

### `GET /v1/pay/public/map/listings`
Every public listing, compact. Supports `ETag` / `If-None-Match`.
`{ "builtAt", "stores": 120, "countries": 31, "items": [ ... ] }`, each item:
`{ "id", "kind": "store"|"place", "name", "cat", "lat", "lon", "approx", "cc", "dgb", "dd", "paid", "new", "hours", "tz" }`

### `GET /v1/pay/public/map/listings/{id}`
The item plus `address`, `description`, `website`, `phone`, `payUrl` (only when the store's pay page is on), and for places
`checkedAt`. 404 for anything not public, whatever the reason.

Never returned by either route: the exact address or point of an approximate listing, store or merchant ids (except the store id
inside `payUrl`), proof links, payment details, review or hidden state.

### `GET /v1/pay/public/map/places?q=`
2 to 60 characters; up to 8 of `{ "name", "region", "cc", "lat", "lon", "tz" }`. 60 a minute per visitor. The text is not logged.

### The page's own routes, on Pay.Web
`GET /map/data/listings`, `GET /map/data/listings/{id}` and `POST /map/data/places` `{ "q" }` give the same answers from the site's own
address, for the page's script. POST, so that search text is in no access log. Kept for a minute, except search results and anything asked
for with a sign-in token. Errors are only `not_found` (also while closed), `invalid_field`, `too_many_requests` or `unavailable` (502);
for suggestions also the API's own 400 and 409.

### `POST /v1/pay/public/map/suggestions`
`{ "name", "category", "address", "town": { "name", "cc", "lat", "lon" }, "dgb", "dd", "proofUrl", "website", "sameAsChecked", "pin": { "lat", "lon" }?, "logo"?, "photo"? }`, at most 230 kB. `logo` and `photo` are JPEGs in base64, with the rules for a merchant's; a refused one is named in `field`. A `pin` more than 50 km from the town is refused with `field` `pin`.
`town` is one of the results of the places route; the server checks it against its own list. While the map is closed it never answers 409,
except to an operator, as that would tell what is listed; operators see similar places when they review.

| Status | `error` | When |
|---|---|---|
| 201 | | stored as waiting; returns no id |
| 400 | `invalid_field` / `proof_required` | input refused, with `field` (`currency` when neither is chosen); does not count against the limit |
| 409 | `maybe_same` | similar public place in that town, returned as `match` (`id`, `kind`, `name`, `cat`, `address`, `cc`); send again with `sameAsChecked: true` |
| 429 | `too_many_requests` | over 5 an hour per visitor (`Retry-After`) |
| 503 | `queue_full` | 200 already waiting |

### `GET /v1/pay/public/map/pictures/{id}`

An approved picture of a listing, or one of a community place, that is public right now, as `image/jpeg` with an `ETag`; 404 otherwise. Items of the list and the card
name theirs in `logo` and `photo` (null without one). The website passes it on at `/map/data/pictures/{id}`, kept by browsers for 4 minutes.

### `POST /v1/pay/public/map/reports`
`{ "targetId", "reason", "note" }`. 201; 400 `invalid_field`; 404 if the target is not public; 429 over 5 an hour per visitor;
503 `queue_full` when 500 are open and this isn't a repeat of one. A repeat also answers 201 and doesn't say so.

Per-visitor limits use `TrustedClient.AddressOf`, as the store pay page does.

## Merchant, on Pay.Api (sign-in token or merchant key; tablet keys refused)

| Route | Does |
|---|---|
| `GET /v1/pay/stores/{id}/map-listing` | The merchant's own full listing, its state, hidden reason, whether confirmation is due, whether the map is open, which currencies it takes, whether the address lookup is on, and `blockers` (`testnet`, `no_receive`) |
| `PUT /v1/pay/stores/{id}/map-listing` | Saves; `publish: true` also publishes. 409 `not_eligible` or `hidden` when publishing, and then nothing is saved. Once public, a listing must stay complete: a bad or missing field gives 400 `invalid_field` with `field` |
| `DELETE /v1/pay/stores/{id}/map-listing` | Takes it off the map and clears its content |
| `PUT .../map-listing/pictures/{logo\|photo}` | `{ "jpeg": base64 }`, a JPEG of 256 x 256 or 800 x 450. Saved at once, also for a draft; puts the listing back in the operators' queue. 400 `invalid_field`, 404 for another kind, 409 `changed`. The listing's state holds `logo` and `photo` (`jpeg`, `waiting`) and `picturesRefused` |
| `DELETE .../map-listing/pictures/{logo\|photo}` | Deletes it; answers the state |
| `POST .../map-listing/confirm` | Restarts the 6 months; restores a lapsed listing |
| `POST .../map-listing/same-place` | `{ "placeId" }`: the community place this store is, or null to take that back. 404 unless it is one of `samePlaces` in the listing's state (public, and a similar name within 15 km or any within 200 m of the public point); 409 `not_published`. Puts the listing back in the operators' queue |
| `POST .../map-listing/request-review` | Hidden listings only; 409 `not_hidden` otherwise. Asking again while a request is open changes nothing |
| `POST /v1/pay/map/find-address` | `{ "q" }` to up to 5 `{ "label", "area", "lat", "lon", "country", "tz" }`. 503 `lookup_unavailable` when it is off or fails; 10 a minute per account |
| `POST /v1/pay/map/find-town` | `{ "q" }` to up to 8 towns or countries from DigiPay's own list; nothing leaves the server |
| `POST /v1/pay/map/near` | `{ "lat", "lon", "country"? }` to `{ "country", "timeZone", "timeZones", "area", "areaLat", "areaLon" }`: what a pin means, and what an approximate listing would show. A POST, so that positions stay out of request logs |

Publish, remove and confirm write `AuditEvents`. Entries never include the exact address of an approximate listing.

## Operator, on Pay.Api (`dps_` sign-in token of a listed Digi-ID; anyone else gets 404)

| Route | Does |
|---|---|
| `GET /v1/pay/operator/map` | Counts and items for the five queues, oldest first: suggestions, reports, listings to look over, places due a check, hidden. Each has its `version`; listings also `accountHasHidden` and `onMap`; reports carry the `listing` or `place` they are about. Suggestions carry `proofUrl` and `similar`, listings `replaces`. `addressLookup` says whether "Find address" is on |
| `POST /v1/pay/operator/map/listings/{id}/{reviewed\|hide\|restore}` | `reason` required for hide. `hide` on a hidden listing keeps it hidden with a new reason and answers the merchant's request |
| `POST /v1/pay/operator/map/places/{id}/{approve\|reject\|remove\|recheck}` | `approve` must carry `lat` and `lon`, and may carry corrected fields. 409 `maybe_same` with `matches` if a similar place is within 200 m (of the area, for a store that shows only its area; the match then says `approx`), unless `sameAsChecked`. On an approved place it corrects it and is recorded as `correct`. `reason` required for reject and remove. 409 `wrong_status` when the action doesn't fit |
| `POST /v1/pay/operator/map/listings/{id}/remove-pictures` | `reason` required; deletes the pictures, the listing stays. 409 `no_pictures`. `reviewed` and `restore` instead approve the pictures that wait |
| `POST /v1/pay/operator/map/places/{id}/remove-pictures` | Deletes the pictures of a waiting or approved place, the place stays. 409 `no_pictures`. `reject`, `remove` and `replace-place` delete them too |
| `GET /v1/pay/operator/map/pictures/{id}` | Any picture, also a waiting one. Items name theirs in `pictures` (`id`, `kind`, `waiting`) |
| `POST /v1/pay/operator/map/listings/{id}/replace-place` | Confirms the place the merchant named is the same; the place becomes `replaced`. 409 `no_place` or `not_on_map`. `reviewed` instead says that it is another one |
| `POST /v1/pay/operator/map/reports/{id}/resolve` | `{ "count" }`: how often it had been reported when the operator looked. 204; 409 `changed` if it was reported again since, so no note is closed unread; 404 once closed. Recorded with the report's reason |
| `POST /v1/pay/map/find-address` | The merchant route above; operators use it to place a suggested pin |
| `PUT /v1/pay/operator/map/open` | `{ "open": true\|false }` |

Actions on a listing or place send `version`; 409 `changed` returns the current one. Every action writes a `MapOperatorAction`. A missing
required `reason` gives 400 `invalid_field`; for the other actions the action itself says why, and `reason` is optional.

Operators see that a listing is approximate, but its exact address is withheld: the public area is enough to judge it.

## Pay.Web, same origin (what the browser calls)

| Route | Passes on to |
|---|---|
| `GET /map/data/listings`, `/map/data/listings/{id}`, `/map/data/places` | the public routes above |
| `POST /map/data/suggestions`, `/map/data/reports` | the same, with the visitor's address headers |

While the map is closed, the page script adds the stored sign-in token to the `GET` routes, if there is one, and Pay.Web passes it
on. Answers to requests with a token are never cached or shared.

Borders and town names are ordinary static files of the site.

`GET /v1/pay/me` adds `isOperator`: `true` for operators only, `false` for everyone else and for every API key; the dashboard uses it to show the operator link. `mapWaiting`: for operators how much waits on their page (suggestions, reports, listings to look over, places due a check, hidden ones asking for another look), otherwise null.

## Settings

| App | Variable | Meaning |
|---|---|---|
| Pay.Api | `DigiPay__OperatorAddresses` | Digi-ID addresses, comma-separated. Empty = nobody |
| Pay.Api | `DigiPay__AddressLookupUrl` | Address of a Nominatim server. Empty, the default = lookup off (research R5) |
| both | `DigiPay__TrustedClientKey` | Existing; needed for per-visitor limits |
