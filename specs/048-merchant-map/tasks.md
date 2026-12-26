# Tasks: DigiPay Merchant Map

**Input**: Design documents in `specs/048-merchant-map/` ([plan](plan.md), [spec](spec.md), [research](research.md),
[data model](data-model.md), [contracts](contracts/), [quickstart](quickstart.md))

**Tests**: included, because the quickstart requires them and this adds public endpoints and private addresses. Write each story's
tests first and see them fail.

**Format**: `[ID] [P?] [Story?] description with file path`. `[P]` = different files, no unfinished dependency.

**Rules for every task**: no new hosted service, storage or paid service (FR-040). The map stays closed until the operator opens
it (FR-039), so each phase can be merged alone. Merging to `main` deploys. Docs change in the same pull request as the behaviour
they describe, and security-relevant pull requests are reviewed and flagged before they are merged (constitution). Commit messages follow Conventional Commits.

## Phase 1: Setup

- [x] T001 Create branch `feature/merchant-map` from `main`, commit the approved amendment in `.specify/memory/constitution.md` (1.4.0) on its own, then the design files in `specs/048-merchant-map/`
- [x] T002 Confirm the starting point is green before any change: run `dotnet test tests/DigiByte.Pay.Api.Tests`, `dotnet test tests/DigiByte.Pay.Web.Tests` and `npm test --prefix src/DigiByte.Pay.Web` (build once first, then run them side by side with `--no-build`). Browser tests start in Phase 3 and need Playwright's browser on this PC: ask before downloading it
- [x] T003 [P] Copy `maplibre-gl` 6.23.1 (`dist/maplibre-gl.mjs`, any worker file it loads, `maplibre-gl.css`, `LICENSE.txt`) into `src/DigiByte.Pay.Web/wwwroot/vendor/maplibre/` with a `README.md` naming the version and source; no CDN
- [x] T004 [P] Write `scripts/map/build-map-data.mjs` and commit its output to `src/DigiByte.Pay.Web/wwwroot/data/map/`: `borders-small.json` (Natural Earth 1:110 million), `borders.json` (1:50 million) and `towns.json` (GeoNames `cities15000`: name, position, size class). Split shapes and lines at the date line so no stray line crosses the globe (research R2). Print raw and compressed sizes; fail above 1 MB compressed in total
- [x] T005 [P] Write `scripts/map/build-places.mjs` and commit `src/DigiByte.Pay.Api/Resources/places.tsv.gz` (GeoNames `cities5000` plus country names: name, alternative spellings, region, country, position, time zone, population); include it as an embedded resource in `src/DigiByte.Pay.Api/DigiByte.Pay.Api.csproj`

## Phase 2: Foundational (blocks every story)

- [x] T006 [P] Create `MapListing.cs`, `MapPlace.cs`, `MapReport.cs`, `MapOperatorAction.cs` and `MapSettings.cs` in `src/DigiByte.Pay.Api/Data/` with exactly the fields in `data-model.md`. Private `Address`, `Lat`, `Lon` and public `PublicAddress`, `PublicLat`, `PublicLon` are separate fields, with a comment saying public code must only read the second set
- [x] T007 Configure the five tables in `src/DigiByte.Pay.Api/Data/DigiPayDbContext.cs`: maximum lengths from `data-model.md`, `Version` as a concurrency token, the indexes it lists (`StoreId` unique; one open report per `TargetId` + `Reason`); then add the EF migration `AddMerchantMap` in `src/DigiByte.Pay.Api/Migrations/`
- [x] T008 Add the tables to older SQLite databases from `src/DigiByte.Pay.Api/Program.cs`, beside the existing statements (`Services/Map/MapSqliteTables.cs` takes them from the model)
- [x] T009 [P] Write `tests/DigiByte.Pay.Api.Tests/MapAreaGridTests.cs`: same place always gives the same centre; two points in one cell give one centre; the public point is at most about 0.8 km away; cells are about 1 km wide at 0°, 45° and 70°; the poles and the date line give valid positions
- [x] T010 [P] Write `tests/DigiByte.Pay.Api.Tests/MapPlaceIndexTests.cs`: finds "Munich" and "München"; ignores case and accents; at most 8 results, larger towns first; nearest place gives time zone and country; refuses under 2 or over 60 characters
- [x] T011 [P] Create `src/DigiByte.Pay.Api/Services/Map/AreaGrid.cs`: rows of 0.01° latitude, cell width in longitude widened by the row's latitude, returns the cell's centre (research R6)
- [x] T012 [P] Create `src/DigiByte.Pay.Api/Services/Map/PlaceIndex.cs`: loads the embedded places on first use, not at start-up; search and nearest place. Store it compactly, as API memory costs money
- [x] T013 [P] Write `tests/DigiByte.Pay.Api.Tests/MapOperatorGateTests.cs`, calling the gate directly: a `dps_` token of a listed Digi-ID passes; an operator's own `dgp_` key, another merchant, an expired token, no sign-in and an empty setting are all refused alike; `/v1/pay/me` has `isOperator` for operators only
- [x] T014 Create `src/DigiByte.Pay.Api/Auth/OperatorGate.cs` reading `DigiPay:OperatorAddresses` (comma-separated); add `isOperator: true` to GET `/v1/pay/me` in `src/DigiByte.Pay.Api/Endpoints/MerchantMeEndpoints.cs`, for operators only
- [x] T015 Create `src/DigiByte.Pay.Api/Services/Map/MapVisibility.cs`, the single place that decides what is public (map open; `PublishedAt` set; `LapsedAt` and `HiddenAt` null; store on mainnet with `Xpub` or `ReceiveAddress`; never `sto_demo_`). Register the map services in `src/DigiByte.Pay.Api/Program.cs`
- [x] T016 Before merging, review Phases 1 and 2 for security (`OperatorGate`: who passes, what a refusal reveals, an empty setting; the new library and data files), fix what it finds, and flag the pull request as security-relevant in its description, with the result; record it in `specs/048-merchant-map/research.md`

**Checkpoint**: tables, place data, operator check and visibility rule exist. Nothing is visible yet.

## Phase 3: User Story 2 - Put my store on the map (P1) 🎯 MVP part 1

Built before User Story 1 because an empty map proves nothing, and the operator's guard must exist before anything is public.

**Goal**: a merchant publishes a listing from the dashboard; the operator looks it over, hides or restores it, and controls when the
map opens.

**Independent test**: publish a listing for a mainnet test store, see it in the operator queue, hide it, and confirm the merchant sees
why and cannot republish.

### Tests

- [x] T017 [P] [US2] Write `tests/DigiByte.Pay.Api.Tests/MapListingRulesTests.cs`: name "2 to 60 characters"; description "optional, up to 280"; website "optional, `https` only, up to 200"; phone "optional, up to 30: digits, spaces, `+ - ( )`"; address up to 200; category in `food`, `shopping`, `services`, `travel`, `health`, `entertainment`, `other`; country two letters; hours "per weekday up to two spans", with an IANA time zone required; positions in range; HTML kept as plain text
- [x] T018 [P] [US2] Write `tests/DigiByte.Pay.Api.Tests/MapListingEndpointTests.cs` for every merchant route and status in `contracts/api.md`: unlisted by default; another merchant gets 404; tablet key gets 403; testnet and no-receive blockers give 409 `not_eligible`; an approximate listing stores the grid centre and area name; audit entries never hold its exact address; deleting the store deletes the listing
- [x] T019 [P] [US2] Write `tests/DigiByte.Pay.Api.Tests/MapHiddenListingTests.cs`: while hidden, edit, remove, recreate and publish never make it public; the merchant sees the reason and can ask for another look; asking again while a request is open changes nothing; an operator who keeps it hidden answers the request, and the merchant can then ask again; only an operator restores; content removed then restored gives a draft
- [x] T020 [P] [US2] Write `tests/DigiByte.Pay.Api.Tests/MapOperatorEndpointTests.cs`: every operator route gives the same 404 to an operator's `dgp_` key, another merchant and no sign-in; queue order and counts; a name or location change returns a listing to the queue, other edits don't; stale `version` gives 409 `changed`; hide needs a reason; `accountHasHidden` also after the hidden store was deleted; the exact address of an approximate listing is never returned; open and close; every action writes a `MapOperatorAction`
- [x] T021 [P] [US2] Write `tests/DigiByte.Pay.Api.Tests/MapAddressLookupTests.cs` with a fake server: only the typed text and DigiPay's User-Agent are sent, nothing about the merchant; one request a second across all callers; 30-day cache; 10 a minute per account; failure or empty setting gives 503 `lookup_unavailable`
- [x] T022 [P] [US2] Write `tests/DigiByte.Pay.Web.Tests/MapListingPanelTests.cs`: route `/merchant/map`; every banner in `contracts/ui.md`; "will appear when the map opens"; publish unavailable until the preview was shown; errors keep what was typed

### Implementation

- [x] T023 [P] [US2] Create `src/DigiByte.Pay.Api/Services/Map/MapListingRules.cs` with the checks from T017, returning `invalid_field` and the field name
- [x] T024 [P] [US2] Create `src/DigiByte.Pay.Api/Services/Map/AddressLookup.cs` (research R5): Nominatim at `DigiPay:AddressLookupUrl`, called only on a button press, short timeout, limits and cache from T021; add country and time zone from `PlaceIndex`. Read the live usage policy first and record the date read in `specs/048-merchant-map/research.md`
- [x] T025 [US2] Create `src/DigiByte.Pay.Api/Endpoints/MapListingEndpoints.cs` with the merchant routes in `contracts/api.md`; map them in `Program.cs`; set public fields through `AreaGrid`; write audit entries
- [x] T026 [US2] Delete a store's listing with the store in DELETE `/{storeId}` in `src/DigiByte.Pay.Api/Endpoints/StoresEndpoints.cs`, keeping its `MapOperatorAction` rows
- [x] T027 [US2] Create `src/DigiByte.Pay.Api/Endpoints/MapOperatorEndpoints.cs`: queue, `reviewed`, `hide`, `restore` and `open`, behind `OperatorGate`; excluded from the public API description
- [x] T028 [P] [US2] Create `src/DigiByte.Pay.Web/wwwroot/js/map/base-map.js`: starts MapLibre with borders and town names, light and dark colours, globe view, scale bar, zoom limit 14, no `glyphs` setting (labels use the device's fonts), reduced-motion option, and a clear result when WebGL is missing. Loads only when a page asks for it
- [x] T029 [US2] Create `src/DigiByte.Pay.Web/wwwroot/js/map/pin-picker.js`: drag, tap or arrow keys move the pin; shows the approximate circle; reports the position to the panel (uses T028)
- [x] T030 [P] [US2] Create `src/DigiByte.Pay.Web/wwwroot/js/map/card.js` and `src/DigiByte.Pay.Web/wwwroot/css/digipay-map.css`: the public card, used by the preview and later by `/map`. Text set as text, never HTML; the "DigiPay hasn't verified them" note; outside links with `rel="noopener noreferrer"`
- [x] T031 [US2] Create `src/DigiByte.Pay.Web/Components/Shared/MapListingPanel.razor` with the five steps in `contracts/ui.md`, including the notes that the address goes to OpenStreetMap (lookup off by default, research R5) and that "Check this spot on OpenStreetMap" shows them the spot
- [x] T032 [US2] Add `new("map", "map", "Merchant map", ...)` under Payments in `src/DigiByte.Pay.Web/Components/Pages/Merchant/DashboardSections.cs`, a map icon in `Components/Shared/Icon.razor` if there is none, wiring only in `Components/Pages/Dashboard.razor`, and update `tests/DigiByte.Pay.Web.Tests/DashboardRouteTests.cs`
- [x] T033 [US2] Create `src/DigiByte.Pay.Web/Components/Pages/MapOperator.razor` (`/operator/map`): "To look over" and "Hidden" tabs, reasons, the open/close switch with a confirmation; others see the normal not-found page. Show its link in `Components/Shared/DashboardShell.razor` only when `isOperator`
- [x] T034 [P] [US2] Write `tests/DigiByte.Pay.E2E/tests/map-merchant.spec.mjs` and its test data in `tests/DigiByte.Pay.E2E/tests/helpers.mjs` (made-up mainnet stores with a public test key; a test merchant and a test operator who sign in through the normal `/v1/pay/auth/challenge` and `/callback` routes, signing with throwaway keys made for these tests; and a fake local address lookup in `scripts/fake-esplora.mjs`). Set `DigiPay:OperatorAddresses` to the test operator's address and `DigiPay:AddressLookupUrl` to the fake in `tests/DigiByte.Pay.E2E/servers.mjs`; a signing library, if needed, is a test-only dependency. Cover: look up an address, move the pin by keyboard, preview, publish; review, hide and restore as operator; axe on the dashboard section and `/operator/map` in light and dark
- [x] T035 [P] [US2] Document this phase: new `docs/MERCHANT_MAP.md` (settings, operator routine, opening and closing), `docs/ARCHITECTURE.md`, `docs/PROCESS_FLOWS.md`, `CHANGELOG.md`, the new variables in `railway.toml`, and merchant help in `src/DigiByte.Pay.Web/Components/Pages/Docs.razor`
- [x] T036 [US2] Before merging, review Phase 3 for security (operator routes, private addresses, audit entries and logs, listing text and links, what goes to the address lookup), fix what it finds, and flag the pull request as security-relevant in its description, with the result; record it in `specs/048-merchant-map/research.md`
- [ ] T037 [US2] When this phase goes live, the maintainer sets `DigiPay__OperatorAddresses` on Pay.Api and confirms `DigiPay__TrustedClientKey` on both apps, following `docs/MERCHANT_MAP.md`; check that `/operator/map` opens for them and nobody else

**Checkpoint**: merchants can prepare listings and the operator can review them. The public sees nothing.

## Phase 4: User Story 1 - Find a place that takes DGB (P1) 🎯 MVP part 2

**Goal**: anyone finds a store by moving the map, searching a town or "Near me", and gets directions.

**Independent test**: with stores in several countries and the map open, find one by town and one by zooming, signed out, and open
directions.

### Tests

- [ ] T038 [P] [US1] Write `tests/DigiByte.Pay.Api.Tests/MapPublicEndpointTests.cs`: 404 `map_closed` on every public route except `status` before opening and after closing, except for an operator; `status` returns only `open`; only the fields in `contracts/api.md`; `payUrl` only when the pay page is on; DGB and DD follow the store's settings; ETag gives 304; removed, hidden, testnet and demo stores are absent; 60 place searches a minute per visitor; search text is not logged
- [ ] T039 [P] [US1] Write `tests/DigiByte.Pay.Api.Tests/MapLocationLeakTests.cs` (SC-005): publish an approximate listing, then search every public response, operator response and audit entry for its exact address and coordinates; republish with small moves inside one cell and see the same public point
- [ ] T040 [P] [US1] Write `src/DigiByte.Pay.Web/tests/js/map-view.test.mjs`: distance and nearest-first order, across the date line too; store-name search; list and map show the same stores; directions links for the three map services, using the area for approximate stores
- [ ] T041 [P] [US1] Write `tests/DigiByte.Pay.Web.Tests/MerchantMapTests.cs`: arrives as full HTML with the counts; closed message; menu and home links absent while closed; pass-through routes forward the visitor's address headers and hide API errors

### Implementation

- [ ] T042 [US1] Create `src/DigiByte.Pay.Api/Services/Map/MapSnapshot.cs`: builds the compact public list through `MapVisibility` at most once a minute, with an ETag; counts stores and countries; `new` = published in the last 30 days
- [ ] T043 [US1] Create `src/DigiByte.Pay.Api/Endpoints/MapPublicEndpoints.cs` with `status`, `listings`, `listings/{id}` and `places`; add the per-visitor limits beside the others in `src/DigiByte.Pay.Api/Program.cs`
- [ ] T044 [US1] Create `src/DigiByte.Pay.Web/MapEndpoints.cs`: same-origin `/map/data/listings`, `/map/data/listings/{id}` and `/map/data/places`, cached for up to a minute, compressed, with `VisitorHeaders`; pass on the sign-in token when the page script sends one, and never cache or share those answers; read `status` from the API and keep it for a minute; map it in `src/DigiByte.Pay.Web/Program.cs`. Check that the static map files are served compressed with a long cache time
- [ ] T045 [US1] Create `src/DigiByte.Pay.Web/wwwroot/js/map/map-page.js`: on a closed map, check once with the stored sign-in token and show the map to an operator (research R3); small borders first, then the rest; pins and groups; list; card with focus handling; search with arrow keys; "Near me" kept entirely in the browser; every state in `contracts/ui.md`; stores at the same address can each be opened, from a short list when zooming can't separate them. Detect clicks on groups through their count labels (research R2)
- [ ] T046 [US1] Add "View on the map" to `MapListingPanel.razor` and "View as operator" to `MapOperator.razor`, and create `src/DigiByte.Pay.Web/Components/Pages/MerchantMap.razor` (`/map`) with the wide and phone layouts in `contracts/ui.md`, the closed message drawn by the server until the script confirms an operator, credits, and a list that works without WebGL; add `/map` to `PublicPages` in `src/DigiByte.Pay.Web/Components/App.razor`
- [ ] T047 [US1] Link the map from `src/DigiByte.Pay.Web/Components/Shared/SiteNav.razor` and `Components/Pages/Home.razor` only while `status` (T044) says it is open; if it can't be read, leave the link out
- [ ] T048 [US1] Write `tests/DigiByte.Pay.E2E/tests/map.spec.mjs`, with the test data of T034: find by town and by zooming; open each of two stores at one address; click groups in the middle and near the edge of the globe; fail on any request to another host; with a fake position, no request contains its coordinates and moving the map sends nothing; data failure, blocked borders file and missing WebGL each show their message; axe; the whole story by keyboard
- [ ] T049 [US1] Measure and write into `specs/048-merchant-map/research.md`: first and repeat download size of `/map` (limits 2 MB and 200 KB, SC-010), API memory with and without places loaded, and on a real phone both the time to visible stores (3 s) and the response to moving and zooming with 10,000 made-up pins (0.5 s). Fix before building filters if a limit is missed
- [ ] T050 [US1] Document this phase in `docs/ARCHITECTURE.md`, `docs/PROCESS_FLOWS.md`, `CHANGELOG.md` and `docs/MERCHANT_MAP.md` (refreshing the map data, credits, measured cost)
- [ ] T051 [US1] Before merging, review Phase 4 for security (new public routes, limits, passing on the sign-in token, exact locations, the visitor's position), fix what it finds, and flag the pull request as security-relevant in its description, with the result; record it in `specs/048-merchant-map/research.md`

**Checkpoint**: MVP. The operator can preview the whole map; keep it closed to the public until Phase 7 is done.

## Phase 5: User Story 3 - Narrow it down (P2)

**Goal**: filters change map and list at once, and any view can be shared as a link.

**Independent test**: combine filters, copy the link, open it on another device and see the same view.

- [ ] T052 [P] [US3] Write `src/DigiByte.Pay.Web/tests/js/map-filters.test.mjs`: each filter alone and combined; "open now" in the store's time zone, past midnight, with two spans and without hours; link written after `#` and read back, nothing after `?`; unknown values ignored; after "Near me" the link has no `at` until the visitor moves the map
- [ ] T053 [US3] Create `src/DigiByte.Pay.Web/wwwroot/js/map/filters.js`: category, DGB, DigiDollar, open now, recently paid, DigiPay stores only; and reading and writing the link in `contracts/ui.md`, all of it after `#`
- [ ] T054 [US3] Add filter chips, "Clear all", the announced result count, "nearest match" when nothing fits, and Share (reuse `wwwroot/share-link.js`) to `src/DigiByte.Pay.Web/Components/Pages/MerchantMap.razor` and `wwwroot/js/map/map-page.js`
- [ ] T055 [US3] Extend `tests/DigiByte.Pay.E2E/tests/map.spec.mjs`: a shared link opens the same view, and neither opening nor reloading it sends coordinates in any request; filters by keyboard; 10,000 made-up listings filter and move within 0.5 s (SC-004). Repeat the timing by hand on a real phone
- [ ] T056 [US3] Document filters and shared links in `docs/PROCESS_FLOWS.md` and `CHANGELOG.md`

**Checkpoint**: Stories 1 to 3 work together.

## Phase 6: User Story 4 - Trust that it is real (P2)

**Goal**: an opt-in "Recently paid with DGB" mark, stale listings leave by themselves, and visitors can report wrong ones.

**Independent test**: pay an opted-in store, run the daily job and see the mark; move the clock 7 months and see the listing leave;
report a store and see it in the operator queue.

- [ ] T057 [P] [US4] Write `tests/DigiByte.Pay.Api.Tests/MapDailyJobTests.cs` with a movable clock: mark only if switched on and a DGB payment completed in the last 30 days; not for DD, simulated or refunded payments; no change between daily runs; lapse at 6 months + 30 days after the latest of publish, edit, confirm or a completed payment in either currency; a payment after lapsing doesn't restore; a missed day is caught up after a restart
- [ ] T058 [P] [US4] Write `tests/DigiByte.Pay.Api.Tests/MapReportTests.cs`: reasons `closed`, `no_dgb`, `wrong_place`, `abusive`, `owner_removal`; note "optional, up to 280"; 5 an hour per visitor; 404 for a target that isn't public; a repeat for the same place and reason raises the count of the open one, also when two arrive together; the first 2 and the latest 3 notes kept, so junk can't keep out a later removal request; a new one is refused with 503 `queue_full` at 500 open, a repeat is not; after resolving, the next one opens a new report; no visitor detail stored or logged; a report never hides anything
- [ ] T059 [US4] Create `src/DigiByte.Pay.Api/Services/Map/MapDailyJob.cs` for the mark, lapsing, and deleting resolved reports and rejected suggestions after 12 months; one short run a day in the existing API process; register it in `src/DigiByte.Pay.Api/Program.cs`
- [ ] T060 [US4] Add "Is this still right?", "Put it back" and the recently-paid switch to `src/DigiByte.Pay.Web/Components/Shared/MapListingPanel.razor`, and the mark to `src/DigiByte.Pay.Web/wwwroot/js/map/card.js`
- [ ] T061 [US4] Check that constitution 1.4.0 is merged or in the same pull request, then add POST `reports` to `src/DigiByte.Pay.Api/Endpoints/MapPublicEndpoints.cs` and `src/DigiByte.Pay.Web/MapEndpoints.cs`, with a per-visitor limit held only in memory, merging of repeats and the cap of 500 open
- [ ] T062 [US4] Create `src/DigiByte.Pay.Web/wwwroot/js/map/report-dialog.js` (sending, errors, focus) with its markup in `src/DigiByte.Pay.Web/Components/Pages/MerchantMap.razor`, and add `resolve` plus a Reports tab to `src/DigiByte.Pay.Api/Endpoints/MapOperatorEndpoints.cs` and `src/DigiByte.Pay.Web/Components/Pages/MapOperator.razor`
- [ ] T063 [US4] Document the paid mark, confirming, lapsing and reports in `docs/PROCESS_FLOWS.md`, `CHANGELOG.md`, `docs/MERCHANT_MAP.md` and `src/DigiByte.Pay.Web/Components/Pages/Docs.razor`
- [ ] T064 [US4] Before merging, review Phase 6 for security (anonymous reports: limits, merging, the cap, nothing stored about the visitor), fix what it finds, and flag the pull request as security-relevant in its description, with the result; record it in `specs/048-merchant-map/research.md`

**Checkpoint**: visitors can flag a fake listing.

## Phase 7: User Story 5 - Suggest a place that takes DGB (P2)

**Goal**: anyone suggests a business; it appears, clearly marked, only after the operator places its pin and approves it.

**Independent test**: suggest a place signed out, confirm it isn't public, approve it and see the community pin; reject another.

- [ ] T065 [P] [US5] Write `tests/DigiByte.Pay.Api.Tests/MapSuggestionTests.cs`: every status in `contracts/api.md`; proof link "required, `https`, up to 500" and never fetched or shown publicly; at least one currency; town must be in our own list; 5 an hour per visitor; 200 waiting at most; similar name in the same town gives `maybe_same`, without revealing hidden, waiting or exact approximate listings
- [ ] T066 [P] [US5] Write `tests/DigiByte.Pay.Api.Tests/MapPlaceReviewTests.cs`: approve needs a pin; reject and remove need a reason; similar place within 200 m gives 409 unless confirmed; not public before approval; recheck after 6 months, gone after 30 more days; removed places flag later suggestions; replacing one with an owner's listing leaves only the listing; places never have a paid mark or pay link
- [ ] T067 [US5] Create `src/DigiByte.Pay.Api/Services/Map/PlaceMatcher.cs`: names compared without case, accents or punctuation; within 15 km of the town's centre when suggested, 200 m when approved
- [ ] T068 [US5] Add POST `suggestions` to `src/DigiByte.Pay.Api/Endpoints/MapPublicEndpoints.cs` and `src/DigiByte.Pay.Web/MapEndpoints.cs`; include approved, recently checked places in `src/DigiByte.Pay.Api/Services/Map/MapSnapshot.cs`
- [ ] T069 [US5] Add `approve`, `reject`, `remove`, `recheck` and `replace-place` to `src/DigiByte.Pay.Api/Endpoints/MapOperatorEndpoints.cs`
- [ ] T070 [US5] Add the Suggestions and "Due a check" tabs to `src/DigiByte.Pay.Web/Components/Pages/MapOperator.razor`: "Find address", pin picker, corrections, and proof links opened without a referrer
- [ ] T071 [US5] Create `src/DigiByte.Pay.Web/wwwroot/js/map/suggest-dialog.js` (town search, "is it this one?", sending, errors, focus) with its markup in `src/DigiByte.Pay.Web/Components/Pages/MerchantMap.razor`: only businesses open to the public, no identity asked, typed text kept on failure
- [ ] T072 [US5] Give community places the outlined diamond pin, note and "last checked" date in `src/DigiByte.Pay.Web/wwwroot/js/map/map-page.js` and `card.js`; add "This is the same place" to `src/DigiByte.Pay.Web/Components/Shared/MapListingPanel.razor`
- [ ] T073 [US5] Extend `tests/DigiByte.Pay.E2E/tests/map.spec.mjs`: suggest, approve, see the pin; report and hide; axe on both dialogs
- [ ] T074 [US5] Document suggestions and their review in `docs/ARCHITECTURE.md`, `docs/PROCESS_FLOWS.md`, `CHANGELOG.md` and `docs/MERCHANT_MAP.md`
- [ ] T075 [US5] Before merging, review Phase 7 for security (anonymous suggestions: limits, proof links, what the duplicate check reveals), fix what it finds, and flag the pull request as security-relevant in its description, with the result; record it in `specs/048-merchant-map/research.md`

**Checkpoint**: the map can be opened to the public from here.

## Phase 8: User Story 6 - Discover something unexpected (P3)

**Goal**: a turning globe, "Surprise me" and "New" marks.

**Independent test**: tap "Surprise me" several times and land on different stores; repeat with reduced motion on.

- [ ] T076 [P] [US6] Write `src/DigiByte.Pay.Web/tests/js/map-surprise.test.mjs`: picks only from matching stores; never the same twice in a row unless it is the only one; nothing to pick gives a message
- [ ] T077 [US6] Create `src/DigiByte.Pay.Web/wwwroot/js/map/discover.js`: slow turning that stops at any touch, scroll, key or typing and pauses in a hidden tab; "Surprise me"; jumps instead of flying with reduced motion; fades groups near the globe's edge
- [ ] T078 [US6] Add "Surprise me" and the "New" mark to `src/DigiByte.Pay.Web/Components/Pages/MerchantMap.razor` and `src/DigiByte.Pay.Web/wwwroot/js/map/card.js`, and cover motion on and off in `tests/DigiByte.Pay.E2E/tests/map.spec.mjs`
- [ ] T079 [US6] Add "Surprise me", the globe and the "New" mark to `docs/PROCESS_FLOWS.md` and `CHANGELOG.md`

## Phase 9: Polish and opening

- [ ] T080 [P] Finish `docs/MERCHANT_MAP.md`: the opening checklist, measured cost, and the saved option for streets
- [ ] T081 [P] Update `docs/ROADMAP.md`, and check that `docs/ARCHITECTURE.md`, `docs/PROCESS_FLOWS.md`, `CHANGELOG.md` and `src/DigiByte.Pay.Web/Components/Pages/Docs.razor` match what was built
- [ ] T082 Run the full checks in `specs/048-merchant-map/quickstart.md`, side by side where independent, and record the results there
- [ ] T083 Repeat the measurements of T049 with everything built, record them in `specs/048-merchant-map/research.md`, and estimate the monthly Railway cost
- [ ] T084 Final security check of the whole feature together, before opening: earlier findings are fixed, and the phases combined leak nothing new; record it in `specs/048-merchant-map/research.md`
- [ ] T085 With the maintainer, following `docs/MERCHANT_MAP.md`: confirm the settings of T037 are still in place, invite merchants to list, walk through the "By hand" steps with a first-time person (SC-001, SC-002) and ask whether they can tell the two kinds of pin apart (SC-009), then the maintainer opens the map

## Dependencies

```text
Setup -> Foundational -> US2 -> US1 -> US3
                                 US1 -> US4 -> US5 -> open the map
                                 US1 -> US6
```

- US2 comes before US1: it creates the listings, the shared map script and the card.
- US3, US4 and US6 only need US1. They touch the same page files, so do them one after another, not at the same time.
- US5 follows US4: both add to the public routes and operator tabs.
- T061 and T068 must not merge before constitution 1.4.0.

## What can run in parallel

- **Setup**: T003, T004, T005.
- **Foundational**: T006 beside T009 to T013.
- **US2**: tests T017 to T022 together; then T023, T024, T028 and T030 together; T034 with T035.
- **US1**: tests T038 to T041 together.
- **US4**: T057 with T058. **US5**: T065 with T066. **Polish**: T080 with T081.

## Implementation strategy

1. **MVP**: Phases 1 to 4 (User Stories 2 and 1). A working map that only the operator can see.
2. **Ready to open**: add Phases 5, 6 and 7. Phase 6 matters most, since reporting is the visitors' defence against fake listings.
3. **Delight**: Phase 8 can come before or after opening.

One pull request per phase, including that phase's docs and security review tasks; Phases 1 and 2 can go together, as they change nothing visible. Stop at each checkpoint and try the story by itself.
