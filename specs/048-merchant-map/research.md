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

**Refused at first**: outside tile services, because the visitor's browser would contact them. Changed on 2026-12-28, see R21.

## R2. Drawing the map

**Decision**: `maplibre-gl` 6.23.1 (BSD-3-Clause), copied into
`wwwroot/vendor/maplibre/` (not `wwwroot/lib/`, which `.dockerignore` leaves out of the live site) at a fixed version and loaded only on `/map` and in the pin picker. The pin icons are part of the site. No label fonts are shipped.

**Rationale**: MapLibre has had a globe view since version 5, groups points itself, draws borders and labels from plain
data files, and has keyboard control. The globe flattens as the visitor zooms in.

**Tested 2026-12-27** with a throwaway page in Edge on a desktop PC: 10,000 made-up pins on the globe.
- Grouping works in globe view, with counts on every group.
- Group labels appear without any font files.
- After a filter change the new pins were drawn in 43 to 195 ms (limit: 500 ms). Phones are not tested yet.

**Found, to handle when building**
- Countries that cross the date line draw a stray line across the globe. The script that builds the borders splits them there
  (done; a test checks it).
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
in the address, which browsers never send to the server; after `?`, opening or reloading a link would send the map position. Blazor's own
script does send it, which needed more care: see R16.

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

**Off by default** (changed in Phase 3). The live policy, read 2026-12-27, says to use the public server only after a deliberate, informed
decision by someone who takes responsibility for following it, and asks software written with AI to point that out. So no address is set
until the maintainer does (`docs/MERCHANT_MAP.md`). It also says not to submit personal data: the form asks "exact or area" first, and
for an area never offers the lookup.

**If it is off, down or finds nothing**: search for the town (R4), then place the pin by hand. Nothing blocks publishing.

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

## R13. Security review of Phases 1 and 2 (T016, 2026-12-27)

Nothing here is reachable by visitors yet: no new route, only `isOperator` on the signed-in `GET /v1/pay/me`. No problem found.

| Checked | Result |
|---|---|
| Who passes `OperatorGate` | Only an unexpired `dps_` sign-in whose Digi-ID address is listed, compared exactly. `ApiKeys.Kind` can't be null, so no key passes as a sign-in. An address is stored only after its signature was verified. |
| Empty setting | Nobody passes, including accounts without a Digi-ID address. |
| What a refusal reveals | The gate returns the same null for every refusal. Endpoints added in Phase 3 must answer it with an empty 404. |
| Private address | Separate fields. `MapVisibility` returns whole rows, so public code must pick fields; T018 and T038 must check this. |
| Tests catch mistakes | Letting keys in, showing hidden listings and returning the exact point were each tried, and tests failed. |
| MapLibre | The package's checksum matches the one npm publishes and the copies are identical. No `eval`, no request to another host while drawing. |
| Data files | No `<` or `>` in any name. Still to be shown as text, never HTML. |

**Remaining risk**: an operator's sign-in lasts 30 days after its last use, like every DigiPay sign-in. Whoever takes over that browser
can act as operator until it is signed out.

**Measured**: map data 546 KB and library 384 KB as gzip (497 KB and 352 KB as the site sends them to current browsers), once per
visitor. Place search keeps 11.6 MB in memory, only after its first use, which takes about 0.9 s; later searches take 1.5 to 4 ms.
Windows doesn't know 3 of the 371 time zones; the Linux image does.

**Migration**: `AddMerchantMap` was run up and down on a throwaway Postgres 16 (2026-12-27): five tables and the filtered unique index
created, then removed.

## R14. Security review of Phase 3 (T036, 2026-12-27)

The pull request is security-relevant: new operator rights, private addresses, and an optional outside service. No open problem found.

| Checked | Result |
|---|---|
| Operator routes | Sign-in token of a listed Digi-ID only. API keys, tablet keys, other merchants and no sign-in get the same answer as an unknown address, also with a broken body: bodies are read after the check. |
| Someone else's listing | Every merchant route looks the store up by account; others get 404. Tablet keys get 403. |
| Private address of an area listing | In no operator answer, audit entry or public field. The public point is the grid centre and the area name comes from that centre, so neither can be traced back. Switching to an area drops the typed address. |
| Logs | What is typed or pointed at travels in request bodies, not addresses. The lookup's own request log is off, and failures log only the kind of error. |
| Text and links | Shown as text everywhere, reversing and invisible control characters removed. Only `https` links without a user name can be clicked, with `noopener noreferrer`. |
| Address lookup | Off until set. `https` only, no redirects, 8 s and 512 KB at most. Sends the typed text and DigiPay's name, nothing about the merchant. |
| Hiding | Editing, publishing, confirming, removing and filling in again were each tried: it stays hidden. An action needs the version the operator saw, and is saved together with its record. |
| Limits | The existing limit for signed-in requests, and 10 lookups a minute per account. |

**Tests catch mistakes**: publishing while hidden, the address in the audit log, the address shown to operators, another merchant's store,
acting on an old version and a different answer to tablet keys were each tried in a copy, and tests failed.

**Remaining risks**: the operator sign-in named in R13. An address typed under "Exact address" is public by the merchant's own choice,
and goes to the lookup service if they press the button.

## R15. Phase 4: measurements (T049) and security review (T051), 2026-12-27

Measured with the published build and 10,000 made-up listings, far more than expected at first.

| What | Result | Limit |
|---|---|---|
| First visit to `/map` | 1.2 MB, of which the list 281 KB | 2 MB |
| Repeat visit | 28 KB; the borders and town names are only asked about ("unchanged") | 200 KB |
| Memory of Pay.Api | 43 MB at rest, 87 MB with the 10,000 listings, 113 MB after a town search too | none set |
| Building the list | 1.1 s the first time, at most once a minute; other visitors get the copy | none set |
| Sorting and filtering the list after moving the map | 1 to 12 ms on a desktop PC | 0.5 s with drawing |

**Not measured: a real phone** (3 s to visible stores, 0.5 s response). The maintainer must do that before the map is opened.

The pull request is security-relevant: new public routes, and a sign-in token passed on by Pay.Web. No open problem found.

| Checked | Result |
|---|---|
| Closed map | Every public route but `status` gives the same 404 to visitors, merchants, API keys and an operator's own key. `status` says only open or closed. |
| Fields | Answers are built from `Public*` fields only; tests compare the complete list of fields. The store id appears only in the pay link, and only when that page is on. |
| Exact place of an area listing | In no public answer, operator answer or record, also when the listing first had its address. Publishing again nearby shows the same point. |
| Limits | 120 reads and 60 town searches a minute per visitor. Without `DigiPay:TrustedClientKey` on both apps all visitors would share them (T037). |
| Passing on the sign-in token | Only on the page's own request while the map is closed, only to three fixed API addresses, reading only. Those answers are `no-store` and never enter the shared copy. |
| Reaching other API routes through Pay.Web | Not possible: a card's id may hold only letters, digits and `_`; search text is encoded and at most 60 characters. |
| Errors | Visitors get one of four codes; the API's text stays on the server. |
| Visitor's position | Used in the browser only. A test follows every request and the live connection and finds no part of it. |
| Search text | Sent in the request body to Pay.Web, so it is in no address there. Pay.Web asks the API with it in the address over the private network; neither app logs it. |
| Typed text and links | Shown as text. Links have `noopener noreferrer`. |
| Other hosts | None contacted until a link is opened. |

**What DigiPay does learn**: the text of a town search and which card is opened, together with the visitor's network address, as on any website.

**Found and fixed while building**: the list hung for everyone if the API didn't answer (now 10 s at most); a finished map replaced the
"couldn't be loaded" message; on phones a found town ended up behind the list; the keyboard position was lost when the map came to rest.

Six faults put in on purpose, one at a time (closed map answering everyone, exact point in the list, exact address on the card, store id
on the card, hidden listing shown, no search limit) were each caught by the API tests.

## R16. Phase 5: links and filters, 2026-12-27

**Found while building**: `blazor.web.js` passes the complete address, with what is after `#`, to the server when it connects or resumes, and
on Back and Forward. A link with `at=` would have told DigiPay the map position, against FR-009.

**Decision**: a small script that runs before it takes the view out of the address and hands it to the map. While the page is used, the
address bar gets search text, filters and open place, never the position; that goes into links people share and into the browser's
history entry, of which Blazor sends only its own part. So the position never reaches DigiPay. Filters and search text aren't
sent on opening either, but may be when a paused connection resumes.

**After "Near me"** the position is left out until the visitor moves the map by dragging or with the arrow keys. Zooming doesn't count: the
middle would still be where they are.

**Timing**: with 10,000 made-up places on a desktop PC, the list and count changed 55 to 76 ms after a filter was pressed (limit: 500 ms); before,
drawing the new pins took up to 195 ms (R2). Moving the map only filters what is already loaded. A real phone has not been measured (T055).

**Checked**: a browser test reads everything the page sends, the live connection included, while a link is opened, reloaded, returned to with Back
and followed by another. With `link.js` blocked on purpose it fails, showing the position in Blazor's `StartCircuit` message.

**Back before the next page arrives** (found 2026-12-29 in CI): Blazor changes the address first and draws the page when the server answers. Until
then the old map is still on screen, so `link.js` took a quick Back for a change of view and kept it from Blazor: the other page then stayed under the
map's address. It now remembers which map was left and lets Blazor handle Back for that one. A browser test holds the server's answers back to force this.

## R17. Security review of Phase 6 (T064, 2026-12-27)

New for visitors: one anonymous route, `POST reports`, allowed by constitution 1.4.0. The pull request must be flagged security-relevant.

**Found and fixed**: the limit counted single addresses. One IPv6 connection usually has a whole /64, so one person could have sent as many reports as
they liked and filled the 500 places. Addresses from the same /64 now count as one visitor.

| Checked | Result |
|---|---|
| Who may report | Anyone, only while the map is open (an operator also before) and only about something that is public then. Drafts, hidden and unknown places give the same 404. |
| Limit | 5 stored reports an hour per visitor, in memory only; refused ones don't count, but every request counts towards the 120 a minute for reading the map. The forwarded address is believed only with the shared key. |
| Merging and cap | One open row per place and reason, also when two arrive at once or two copies of the API run: the database's unique index decides. 500 open; two overlapping copies during a deploy could go a few over. |
| What is stored | Place, reason, count, up to 5 notes and three times. No address, account or browser. Neither note nor address is logged. |
| What a report can do | Nothing public changes, whatever the count. Merchants aren't told about reports. |
| Notes | Up to 280 characters, control and direction characters removed, shown as text and never as a link. |
| Other sites | The route takes JSON only, which a browser doesn't send from another site without asking first. |
| Closing | Operators only, others get the same empty 404. It names the count that was seen, so a new note can't be closed unread. Closing and its record are saved together. |
| Recently paid | Counts payments before today (UTC) only, so a restart can't show that one has just come in. The public answer is yes or no. |
| Tests catch mistakes | Eleven rules were each broken on purpose, among them the limit, the cap, merging, who may close and what counts as paid. Tests failed every time. |

**Also run on Postgres 16**, as in production, because the other tests use SQLite: the tests of the daily job, reporting and closing passed.

**Remaining risks**:

- Someone with many connections can still fill the 500 places. Repeats of open reports are taken then, new ones are refused until an operator clears the list.
- The count can come from one person, and nobody proves that a business is theirs. The operators' page and `docs/MERCHANT_MAP.md` say so.
- A merchant can pay themselves to get "Recently paid". It says that a payment was completed, not who made it.
- Deleting a store deletes the reports about it. The record that an operator hid its listing is kept.

## R18. Security review of Phase 7 (T075, 2026-12-27)

New for visitors: one anonymous route, `POST suggestions`, allowed by constitution 1.4.0. New for merchants: naming a community place as theirs.
New for operators: approving, correcting, rejecting, removing, checking and replacing places. The pull request must be flagged security-relevant.

| Checked | Result |
|---|---|
| Who may suggest | Anyone, only while the map is open (an operator also before). Nothing is public until an operator has set a pin and approved it. |
| Limit | 5 stored suggestions an hour per visitor, counted apart from reports and in memory only; a whole IPv6 /64 is one visitor. Every request counts towards the 120 a minute for reading the map. At most 200 wait. |
| What is stored | What was typed, the town from our own list and the times. No address, account or browser of the sender. Nothing of it is logged. |
| Proof link | Must be `https`, up to 500 characters, without a user name. DigiPay never opens it. Only operators get it; it opens in a new tab without telling the other site where they came from. The page makes a link of it only if it starts with `https://`. |
| "Is it this one?" | Visitors are asked only about what is public then, compared by the public point. Hidden, waiting and removed ones are never mentioned, so nobody can find out about them this way. |
| What is typed | The same rules as for listings; control and direction characters are removed and it is shown as text. The town must be exactly one of our own list. |
| Operators' actions | Others get the same empty 404. Each names the version that was seen, so a change in between is refused. Each is recorded, saved together with the change. |
| Same place | A merchant can name only a public place near their own published listing. That changes nothing public: an operator decides, and only while the listing is on the map. |
| Other sites | The route takes JSON only, which a browser doesn't send from another site without asking first. |
| Tests catch mistakes | Eleven rules were each broken on purpose, among them the limit, the cap, what the question reveals, the proof link and who may approve. Tests failed every time. |

**Nothing had to be fixed. Also run on Postgres 16**, as in production, because the other tests use SQLite: all 39 tests of suggesting and reviewing passed.

**Remaining risks**:

- Someone with many connections can fill the 200 places. The form then says that suggestions aren't possible right now, until an operator clears the list.
- A proof page can be faked or changed later, and it is a stranger's link. `docs/MERCHANT_MAP.md` tells operators how to handle it.
- An operator could approve somebody's home. The form, the operators' guide and "This is my business, please remove it" are the safeguards.
- A merchant could name a competitor's place as theirs. The operator sees both before deciding.

## R19. Measurements with everything built (T083, 2026-12-27)

Measured like R15: the published build and 10,000 made-up listings, on a desktop PC.

| What | Now | Phase 4 (R15) | Limit |
|---|---|---|---|
| First visit to `/map` | 1.2 MB, of which the list 281 KB | 1.2 MB | 2 MB |
| Repeat visit | 36 KB, nearly all of it the page itself | 28 KB | 200 KB |
| List of places shown | 2.6 s on the first visit, 1.0 s on a repeat | not measured | 3 s, on a phone |
| Memory of Pay.Api | 45 MB at rest, 90 MB with the listings, 109 MB at most after a town search | 43, 87 and 113 MB | none set |
| Memory of Pay.Web | 65 MB at rest, 86 MB with the list, up to 107 MB after two visits | not measured | none set |
| Building the list | 0.7 s, at most once a minute; others get the copy in 0.03 s | 1.1 s | none set |

The 2.6 s were measured right after the start, on a fast connection to the same computer. **Still not measured: a real phone**, which is part of the
opening checklist in `docs/MERCHANT_MAP.md`.

**Monthly cost, estimated** with the prices on Railway's page on 2026-12-27 (memory $10 per GB, processor $20 per vCPU, sending $0.05 per GB):

| Part | 10,000 listings, 1,000 first visits |
|---|---|
| Memory, about 0.065 GB in Pay.Api and 0.04 GB in Pay.Web | $1.05 |
| Sending, 1.2 GB | $0.06 |
| Processor: at most 0.7 s a minute for the list, if somebody looks all day and night | up to $0.23 |
| Storage: about 1 KB a listing in the existing database | under $0.01 |
| **Together** | **about $1 to $1.50** |

It is an estimate: memory on Railway's Linux machines can differ from this PC, and how much a real visitor uses isn't known yet.

## R20. Final security check of the whole feature (T084, 2026-12-27)

Read again as one: every public, merchant and operator route, the way through Pay.Web, the page's scripts, the daily run and deletion. The
pull request must be flagged security-relevant.

**Found and fixed: approving a community place could give away a private address.** A merchant working from home shows only their area. If a
visitor then suggested the same business with its street address, the operator was warned only if the pin was within 200 m of the area's centre,
and not told that the address is private on purpose. The check now covers the whole area, and the operator's page says that the store shows
only its area and that the suggestion should be rejected if it is the same business. Visitors still learn nothing new. Tests put a
store near the corner of its area, both visible and hidden.

| Phases together | Result |
|---|---|
| Closed map | Every public route starts with the same check, also reports and suggestions. Only `status` answers. |
| Answers side by side | List, card, "Is it this one?" and "Is your store already on the map?" give only published fields. None says that something is hidden, waiting, removed or has left. |
| Reports and suggestions | Answer the same for a hidden place as for one that never existed. Neither changes what is public. |
| "Recently paid", "New" and the check date | Give a 30-day range, the day of publishing roughly, and when an operator checked. No amounts, no payment times. |
| Position | "Near me", "Surprise me" and Share together send and share no position. |
| Limits | Reports and suggestions are counted apart, and all of them per visitor, only if `DigiPay__TrustedClientKey` is set on both apps (opening checklist). |
| Operators | Only the Digi-ID sign-in counts. Everyone else gets the same empty 404, before anything they sent is read. Every action is recorded. |
| Logs | No address, search text, position or visitor. |
| Deleting a store | Takes its listing and the reports about it along. The record that it was hidden stays, without content. |
| Libraries | No known vulnerabilities in the NuGet packages of both apps or in MapLibre 6.23.1. |
| Earlier findings | The points R13 left for later phases (empty 404, public fields only) are done and tested. |

**Remaining risks**, all accepted before: those in R13, R14, R17 and R18. The first one to act on is that somebody has to look at the review page
regularly. An operator can also still approve a home by mistake if the merchant used another name; "This is my business, please remove it" is the way back.

## R21. Streets close up (2026-12-28)

**Decision**: From zoom 10.5 the public map adds vector streets from [OpenFreeMap](https://openfreemap.org/) (OpenStreetMap data), up to zoom 17.
`streets.js` adds the source only when the map gets that close, so whoever stays further out never contacts it.

**Rationale**: The user wants streets, and by themselves. OpenFreeMap costs nothing, needs no account or key, has no limit on views and allows
commercial use. Hosting the file ourselves would cost money every month (R1).

**What it sees**: the visitor's network address, that the request comes from DigiPay's website, and which squares of the map are loaded. Its
[privacy policy](https://openfreemap.org/privacy/) (read 2026-12-28): no cookies; access logs without network addresses; error logs may hold them for 7
days and logs of security incidents for 30. Cloudflare delivers the data.

**"Near me"**: the squares around a visitor would tell OpenFreeMap roughly where they are. So that view has no streets, and the source is
taken away, until the visitor moves the map or picks a place or town.

**What we take from it**: only map data. The styles are ours, letters come from the device, and the credit is our own text, because the map
library would put the one in the answer on the page as HTML, where a sign-in is stored.

**When it fails**: no promise of availability, and it may stop at any time. The simple map stays, with "Some of the map couldn't load" and Retry.

**The other maps**: first left out, because in the dashboard the pin can be a private address. The user asked for them, as a pin can't be
placed well without streets. OpenFreeMap sees squares of the map, about 1.5 km wide or more, and never the pin; the form says so.

## R22. Exact spots (2026-12-28)

**A pin in a suggestion** uses the position fields a place has anyway, so no new column. It isn't public before an operator approves, who reads
that the sender placed it. The API refuses one more than 50 km from the town.

**"Use my location"** is read in the browser and becomes the pin, which is sent like any other. How exact the device is isn't sent.

**Street View**: Google's [Maps URLs](https://developers.google.com/maps/documentation/urls/get-started) are plain links. Showing the photos in the page
would need a Google key and tell Google about every visitor who opens a card. Not every street has photos.

## Sources

- [Natural Earth](https://www.naturalearthdata.com/), packaged as [world-atlas](https://github.com/topojson/world-atlas)
- For the option kept for later: [Protomaps downloads](https://docs.protomaps.com/basemaps/downloads),
  [Railway bucket billing](https://docs.railway.com/storage-buckets/billing), [Railway pricing](https://docs.railway.com/reference/pricing)
- [MapLibre GL JS](https://maplibre.org/projects/gl-js/), [globe view](https://maplibre.org/roadmap/maplibre-gl-js/globe-view)
- [Nominatim usage policy](https://operations.osmfoundation.org/policies/nominatim/),
  [Nominatim hosting needs](https://www.geoapify.com/nominatim-geocoder/)
- [GeoNames downloads](https://geonames.org/export/)

## R23. Logos and photos (2027-01-02)

**Decision**: pictures are made small in the browser, sent as a JPEG of one fixed size per kind, cleaned by the API and kept in the database.

- **No picture library on the server.** The API reads only the parts of the file, leaves out everything but the picture (place, time, device,
  notes, anything after the end) and refuses other formats and sizes. It never decodes a picture, so a harmful one can't attack a decoder there.
- **In the database**, at most 160 kB per listing: no storage service, no recurring cost, and deleting a listing or account takes its
  pictures along. Worth another look at a few thousand listings with pictures.
- **Looked over before they are public**, unlike the text of a listing, because one bad picture does more harm than a bad sentence.

**Also for "Add your business"** (FR-044): anyone can send these, so they count towards the same 5 suggestions an hour, at most 200 places
(about 32 MB) can wait, and pictures are deleted with a refusal instead of being kept for 12 months like the suggestion itself.
