# Research: DigiPay Merchant Map

Checked 2026-12-27. Sizes in R1 were measured from the live file; prices come from the vendors' published pages.

## R1. Map background

**Decision**: A lightweight world map built into the site: country borders from Natural Earth at 1:50 million (public domain) and
town names from GeoNames (CC BY 4.0). No map file to host, no storage bucket, no map server. Decided by the maintainer on
2026-12-27, to avoid hosting costs that DigiPay's income doesn't cover.

Measured download sizes, compressed:

| Part | Size |
|---|---|
| Country borders, small version for the opening globe | 37 KB |
| Country borders, detailed version | 224 KB |
| 34,313 town names (places over 15,000 people, and capitals) | 450 KB |
| Map drawing library (R2) | 265 KB |
| **All together** | **about 1 MB, once per visitor, then cached** |

Labels need no font files: the library draws them with the device's own fonts (tested, see R2). The small borders load first, so the globe appears quickly;
the rest follows.

**What it doesn't show**: streets, rivers, terrain. Zoomed into a town, pins sit on a plain background with the town's name and a
scale bar. Zoom stops at 14, where shops about 100 m apart are clearly separate. The visitor gets streets from "Directions", and the
merchant checks the pin with a link to OpenStreetMap.

**Bonus**: everything is downloaded whole, so DigiPay never learns which part of the world a visitor looks at.

**Alternative kept for later**: a Protomaps file of OpenStreetMap data in a Railway bucket. Measured from the 2026-12-25 build:
18.0 GB up to zoom 12, 36.4 GB up to 13 (main streets), 69.6 GB up to 14. At published prices the 36 GB would cost about $0.55 a
month to store, plus $0.05 per GB sent to visitors. It can be added as a layer under the pins without changing the page, the
listings or the API.

**Refused**: outside tile services, because the visitor's browser would contact them.

## R2. Drawing the map

**Decision**: `maplibre-gl` 6.23.1 (BSD-3-Clause), copied into
`wwwroot/lib/map/` at a fixed version and loaded only on `/map` and in the pin picker. The pin icons are part of the site. No label fonts are shipped.

**Rationale**: MapLibre has had a globe view since version 5, groups points itself, draws borders and labels from plain
data files, and has keyboard control. The globe flattens as the visitor zooms in.

**Tested 2026-12-27** with a throwaway page in Edge on a desktop PC: 10,000 made-up pins on the globe.
- Grouping works in globe view, with counts on every group.
- Group labels appear without any font files.
- After a filter change the new pins were drawn in 43 to 195 ms (limit: 500 ms). Phones are not tested yet.

**Found, to handle when building**
- Countries that cross the date line draw a stray line across the globe. The script that builds the borders must split them there.
- Asking the map which group circles are on screen returned 16 of 45; asking for their count labels returned all 45. Clicks must
  be tested on groups all over the globe, not only in the middle.
- Groups crowd together at the globe's edge. Fade those near the edge.

**Alternatives considered**: Leaflet (no globe, no vector maps); Mapbox GL (not open source, needs an account); a separate 3D
globe library (two map engines to keep in step).

No WebGL in the browser: the list, search and filters work and the page says the map can't be shown.

## R3. Who runs the page: browser or server

**Decision**: The `/map` page is a normal DigiPay page (Blazor, rendered on the server first), but a plain JavaScript module
owns the map, list, filters, search box, "Near me", and the report and suggestion dialogs.

**Rationale**: DigiPay pages are Blazor Server, so any click handled there travels to the server. Handling "Near me" there
would send the visitor's position to DigiPay, which FR-003 forbids. It also keeps moving and filtering instant, and the page
keeps working if the live connection drops.

The whole map is downloaded at once (R1), so moving around it sends nothing to DigiPay either. The shareable view goes after `#`
in the address, which browsers never send to the server; after `?`, opening or reloading a link would send the map position.

The sign-in token is in the browser's storage, so the server can't tell an operator when it first draws `/map`. While the map is
closed the page shows the closed message; if a token is stored, the script asks for the listings with it and shows the map on success.

## R4. Finding a place (visitors)

**Decision**: GeoNames `cities5000` (about 50,000 places, CC BY 4.0) plus country names, trimmed and shipped with Pay.Api and
searched in memory. Store names are searched in the browser from the listing data.

**Rationale**: No outside service sees what visitors type, no limits, and it keeps working when others are down. It knows
alternative spellings, and each place's time zone and country.

**Alternatives considered**: running Photon or Nominatim ourselves (one source recommends 32 GB of memory and 700 GB of fast disk
for a world Nominatim); a public search service (typing-ahead is forbidden on the public Nominatim server).

## R5. Finding an address (merchants)

**Decision**: Pay.Api asks the public OpenStreetMap Nominatim server when a signed-in merchant presses "Find address". Never
while typing. One request a second for the whole of DigiPay, answers cached for 30 days, service address set by an environment
variable. Only the typed address is sent.

**Rationale**: Volume is a few lookups per merchant. The
[usage policy](https://operations.osmfoundation.org/policies/nominatim/) allows at most 1 request a second across all users,
forbids typing-ahead, and requires an identifying User-Agent, a visible credit, caching, and being able to switch service
without a software update. This design meets each point. Re-read the live page before release: the search result was an old copy.

**If it is down or finds nothing**: search for the town (R4), then place the pin by hand. Nothing blocks publishing.

The form says that the typed address is sent to OpenStreetMap to find it, and offers placing the pin by hand instead. This
matters most to people working from home.

## R6. Approximate area

**Decision**: The server moves the point to the centre of a fixed grid cell of about 1 km and stores it as a separate public
point. The public address is an area name the merchant sees in the preview. Public code reads only the public fields.

**Rationale**: The same place always gives the same cell, so republishing reveals nothing more. A random shift would average out
over several edits.

## R7. Opening hours and country

**Decision**: Time zone and country are suggested from the nearest GeoNames place and can be corrected by the merchant. Hours are
weekly, with up to two spans a day, and may run past midnight. "Open now" is worked out in the browser.

## R8. "Recently paid with DGB"

**Decision**: A job refreshes the mark once a day (UTC) from paid or confirmed DGB payments in the last 30 days. Simulated and
refunded payments don't count, nor do DigiDollar ones, because the mark names DGB.

**Rationale**: If the mark appeared the moment a payment arrived, someone watching could tell when it was. Once a day hides it.

## R9. Listings that go quiet

**Decision**: The same job marks a listing as lapsed 6 months and 30 days after the latest of: published, edited, confirmed, or a
completed payment in either currency. Stored, not worked out on the fly, so only the merchant brings it back.

## R10. Operators

**Decision**: `DigiPay:OperatorAddresses` on Pay.Api lists Digi-ID addresses. A caller is an operator only with a sign-in token
(`dps_`), never an API key, and only if the account's Digi-ID address is listed. Anyone else gets the same 404 as an unknown
address. Operator actions go in their own table, because merchants can read `AuditEvents`.

Actions send back the version the operator was looking at; if the merchant changed the listing meanwhile, the action is refused
and the new version shown.

## R11. Anonymous suggestions and reports

**Decision**: 5 suggestions and 5 reports an hour per visitor, at most 200 suggestions waiting and 500 reports open. Open reports
for the same place and reason are merged, as the constitution requires intake to be deduplicated. The count isn't proof of
different people. The visitor's address is used
only for the limit, in memory, and never stored. DigiPay never opens a proof link; it only shows it to the operator.

**Constitution**: Principle II describes an intake relay that forwards submissions "to a project-owned repository", and the Auth
boundary lets only such an endpoint be anonymous. Keeping submissions in DigiPay's database was not covered by 1.3.0. Version
1.4.0, approved 2026-12-27, allows it. Text added to Principle II:

> DigiPay MAY keep public contributions to its merchant map (suggested places and reports) in its own database instead of
> forwarding them, provided they are visible only to named operators, nothing is published without an operator's approval, no
> submitter identity is stored, and every other intake rule in this principle applies.

and to the Auth boundary, after the intake exception:

> The same exception covers DigiPay's merchant-map suggestions and reports, which create only operator review items.

**Alternative considered**: GitHub items, as for sponsors. Refused in the spec: proof links and removal requests would be public.

## R12. Getting listing data to the browser

**Decision**: One compact list of every public listing (position, name, category, flags, hours), built at most once a minute,
compressed and cached with an ETag. The full card is fetched when opened. Pay.Web passes both on from Pay.Api.

**Rationale**: With 10,000 listings filters still answer at once, with no request per map move. A change shows within 5
minutes: one minute on the API, up to one on Pay.Web and one in the browser.

## Sources

- [Natural Earth](https://www.naturalearthdata.com/), packaged as [world-atlas](https://github.com/topojson/world-atlas)
- For the option kept for later: [Protomaps downloads](https://docs.protomaps.com/basemaps/downloads),
  [Railway bucket billing](https://docs.railway.com/storage-buckets/billing), [Railway pricing](https://docs.railway.com/reference/pricing)
- [MapLibre GL JS](https://maplibre.org/projects/gl-js/), [globe view](https://maplibre.org/roadmap/maplibre-gl-js/globe-view)
- [Nominatim usage policy](https://operations.osmfoundation.org/policies/nominatim/),
  [Nominatim hosting needs](https://www.geoapify.com/nominatim-geocoder/)
- [GeoNames downloads](https://geonames.org/export/)
