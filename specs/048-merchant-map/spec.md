# Feature Specification: DigiPay Merchant Map

**Feature Branch**: `feature/merchant-map`

**Created**: 2026-12-27

**Status**: Draft

**Input**: User description: "I want to expand the digipay for merchants. Let's create a new page where we can plot the merchants address on the map. This will be public for users to know where the merchants are located in the whole world that accept DGB for services. An interactive one, with filters etc. Modern and easy to navigate UI/UX. User journey should be not difficult. Surprise me."

## Clarifications

### Session 2026-12-27

- Q: How should a store's listing go live? → A: At once when the merchant publishes it. Visitors can report it and the
  operator can hide it.
- Q: Which businesses should the map include? → A: DigiPay stores, and also other DGB-accepting businesses suggested by
  the community. Suggestions appear only after the operator approves them, and look different from DigiPay stores.
- Q: Where does the operator review community suggestions and visitor reports? → A: On a private operator page in DigiPay,
  opened with Digi-ID sign-in by the accounts the operator has named. Reports and proof links stay private.
- Q: May a visitor's browser load the map background from an outside map company? → A: No. DigiPay serves it, so
  visitors contact only DigiPay.
- Q: What happens to a listing whose merchant never signs in again? → A: It leaves the public map after 7 months without
  a completed payment or a confirmation, whether or not they signed in.
- Q: What proof must a suggestion include? → A: A link to a public web page or post showing that the business takes DGB.
- Q: How does the map guard against listings in the name of someone else's business? → A: They still go live at once, but
  the card says the details come from the merchant and are not verified, and new listings and name or location changes go
  to the operator page to be looked over afterwards.
- Q: How can a hidden merchant listing come back? → A: Only when the operator restores it. The merchant can correct it and
  ask for another look.
- Q: When does the map become public? → A: Merchants can prepare listings first. The operator opens the public page when
  satisfied with it.
- Q: Is a detailed map background needed? → A: No. A lightweight world map with country borders and town names is built into
  the site, with no extra storage. Streets can be added later if DigiPay's income justifies the cost.
- Q: What may the feature cost to host? → A: As little as possible, as the project has no funding yet: no new hosted service
  or storage, and only free outside services.
- Q: How does someone suggesting a business give its location? → A: They type the address and choose the town. The operator
  places the exact pin when approving.

### Session 2026-12-28

- Q: How does a business owner without a DigiPay account get on the map, and can that start before the map opens? → A: On a public
  page "Add your business" with the suggestion form, worded for owners. It also works while the map is closed; the operator
  checks each one as before.
- Q: Should the map show streets when zoomed in, although the visitor's browser then contacts another company? → A: Yes, by
  itself and without a button, from OpenFreeMap, which is free. This replaces the answers above that ruled streets out.
- Q: Can the forms be more exact? → A: Yes. Streets and "Use my location" in the merchant's form, an optional pin in the suggestion form, and
  street photos. These are links to Google Street View, as showing them inside the page would need a Google account.

## User Scenarios & Testing *(mandatory)*

### User Story 1 - Find a place that takes DGB (Priority: P1)

Anyone, without an account, opens the merchant map from DigiPay's menu or a shared link. They see the whole world with
every listed store on it, move to a place they care about (by dragging, searching for a city, or tapping "Near me"),
tap a store, and see what it is, where it is and how to get there.

**Why this priority**: This is the feature. With only this, DGB holders can find somewhere to spend.

**Independent Test**: With a few listed stores in different countries, open the page signed out, find one by searching
its city and another by zooming, and open directions to each.

**Acceptance Scenarios**:

1. **Given** a signed-out visitor, **When** they open the map, **Then** they see a world view with the listed stores and
   how many stores and countries are on it, with no sign-in or location prompt.
2. **Given** many stores close together, **When** viewed from far out, **Then** they appear as one group with a count
   that opens up as the visitor zooms in or taps it.
3. **Given** a store on the map, **When** the visitor taps it, **Then** a card shows its name, category, address or
   area, short description, accepted currencies, and any opening hours, website and phone number the merchant gave.
4. **Given** an open store card, **When** the visitor taps "Directions", **Then** the location opens in a maps app or
   website of theirs.
5. **Given** a visitor taps "Near me" and allows location, **When** the map moves, **Then** the nearest stores are listed
   closest first with their distance.
6. **Given** a visitor refuses location, **When** the map stays put, **Then** they are invited to search for a place
   and nothing else stops working.

---

### User Story 2 - Put my store on the map (Priority: P1)

A signed-in merchant opens "Merchant map" in the dashboard, enters the store's address, checks that the pin is in the
right spot (dragging it if not), picks a category, sees exactly what the public will see, and publishes.

**Why this priority**: Without listings the map is empty. It must be quick, and nothing may become public by surprise.

**Independent Test**: Sign in with a configured store, publish a listing, then see it on the public map signed out;
unpublish it and see it disappear.

**Acceptance Scenarios**:

1. **Given** a merchant who has done nothing, **When** anyone views the map, **Then** nothing from that
   merchant's DigiPay account appears.
2. **Given** a typed address, **When** the merchant looks it up, **Then** a pin is placed and they can move it before
   publishing, and open the spot on OpenStreetMap to check it against streets.
3. **Given** an address that cannot be found, **When** the lookup fails, **Then** the merchant can place the pin by hand.
4. **Given** a merchant who works from home, **When** they choose "show approximate area only", **Then** the public
   sees only the area, and the exact address and point are not obtainable from the public page.
5. **Given** a completed form, **When** the merchant reviews it, **Then** they see a preview of the public card and a
   plain statement that it will be visible to everyone, before they publish.
6. **Given** a published listing, **When** the merchant edits or removes it, **Then** the public map reflects it within
   5 minutes.
7. **Given** a store on a test network or not yet able to receive payments, **When** the merchant opens the page,
   **Then** they are told what to finish first and cannot publish.
8. **Given** the public page has not been opened yet, **When** a merchant publishes, **Then** they are told the listing
   will appear when the map opens, and no visitor can see it before then.

---

### User Story 3 - Narrow it down (Priority: P2)

A visitor looks for something specific: a café, open now, that takes DigiDollar. They tap filters and the map and list
update together. They can send the result to a friend as a link.

**Why this priority**: Filters matter as listings grow, but a small map is useful without them.

**Independent Test**: With stores of mixed categories and currencies, apply each filter alone and combined, check the map
and list agree, then open the copied link on another device.

**Acceptance Scenarios**:

1. **Given** the map, **When** a visitor picks filters, **Then** the map, list and result count all update at once,
   without a separate "apply" step.
2. **Given** active filters, **When** the visitor looks at the page, **Then** each one is visible and can be removed on its own or
   all together.
3. **Given** filters that match nothing in view, **When** results are empty, **Then** the visitor is offered the
   nearest match or clearing the filters, not a blank map.
4. **Given** a filtered view or an open store, **When** the visitor shares the link, **Then** it opens to the same view.

---

### User Story 4 - Trust that it is real (Priority: P2)

Maps of crypto-friendly shops tend to go stale: visitors turn up and the shop no longer accepts the coin. Because
DigiPay handles the payments, a store that agrees can show a "Recently paid with DGB" mark based on real payments.
Visitors can also report a listing that is wrong.

**Why this priority**: This is what sets the map apart from an ordinary directory, and one wasted trip costs a user's trust.

**Independent Test**: Complete a payment at a store that turned the mark on and see it appear by the next day; do the same for a store
that did not and see nothing.

**Acceptance Scenarios**:

1. **Given** a store that opted in and had a completed payment in the last 30 days, **When** its card is opened,
   **Then** it shows the mark, and never an amount, count, date or time.
2. **Given** a store that did not opt in, **When** its card is opened, **Then** nothing about payment activity is said.
3. **Given** a wrong or closed store, **When** a visitor reports it with a reason, **Then** the report is recorded for
   the operator without an account being needed.
4. **Given** a listing with no completed payment and no confirmation by its merchant for 6 months, **When** the merchant
   signs in, **Then** they are asked to confirm it.
5. **Given** that no payment or confirmation follows within 30 more days, **When** that time is up, **Then** the listing
   leaves the public map even if the merchant never signed in, and is kept for them to restore in one step.

---

### User Story 5 - Suggest a place that takes DGB (Priority: P2)

Someone knows a business that takes DGB but does not use DigiPay. Without an account they suggest it: name, address, town,
category and a public link showing that it takes DGB. The operator checks it, and once approved it appears on the map
marked as suggested by the community, clearly different from DigiPay stores.

**Why this priority**: It fills the map with places DigiPay does not know about, but the map already works with DigiPay
stores alone.

**Independent Test**: Send a suggestion signed out and check it is not public; approve it and see it with the community
mark; reject another and see that it never appears.

**Acceptance Scenarios**:

1. **Given** a visitor on the map, **When** they send a suggestion, **Then** they are told it will be checked first, and
   it is not public.
2. **Given** a waiting suggestion, **When** the operator places its pin and approves it, **Then** it appears with a community mark and the
   date it was last checked.
3. **Given** a suggestion in the same town as a listed place with a similar name, **When** it is entered, **Then** the visitor is
   shown that place and asked whether it is the same one.
4. **Given** a community place whose owner joins DigiPay, **When** they publish their store there, **Then** they can
   say it is the same place, and once the operator confirms, only the owner's listing remains.
5. **Given** an owner who does not want their business on the map, **When** they ask for removal through the report form,
   **Then** the operator can remove it and later suggestions of it are flagged.

---

### User Story 6 - Discover something unexpected (Priority: P3)

A visitor who is just curious sees a slowly turning globe on arrival, taps "Surprise me", and is flown to a random
store somewhere in the world, with its card open. Newly listed stores are marked as new.

**Why this priority**: It is the delight. It shows DGB's worldwide reach at a glance, but nobody needs it to find a shop.

**Independent Test**: Tap "Surprise me" several times and land on different stores; repeat with reduced motion on.

**Acceptance Scenarios**:

1. **Given** the opening view, **When** the visitor touches, scrolls, types or presses a key, **Then** the motion stops
   at once and they are in control.
2. **Given** filters are on, **When** "Surprise me" is tapped, **Then** it picks only from matching stores, and does not
   repeat the last one if there is another.
3. **Given** a device set to reduce motion, **When** the page opens or "Surprise me" is tapped, **Then** the view
   changes without spinning or flying.
4. **Given** a store listed in the last 30 days, **When** shown, **Then** it is marked as new.

### Edge Cases

- No stores in the region, or none at all: the page invites merchants to be the first, never showing invented ones.
- Several stores at one address: each can still be opened.
- One merchant with several stores: each is published separately.
- The map can't be drawn, or place search is unavailable: the list, search by store name and filters still work, and the page
  says what is unavailable.
- The listing data is unavailable: the page says so and offers a retry, rather than showing an empty world.
- Stores near the date line or poles, and addresses in any script or country format.
- Opening hours use the store's local time, including hours past midnight; stores without hours are left out of
  "open now".
- A store is deleted, or can no longer receive payments: it leaves the public map.
- DigiDollar is turned off for a store: its card and the filter stop showing DigiDollar.
- A suggestion's proof link is dead, private or unrelated: the operator rejects it.
- A listing carries abusive text, a harmful link, or the name or address of a business that isn't the merchant's: the
  operator hides it.
- Approximate-area stores: distance and directions refer to the area and say so; repeated viewing or republishing
  does not reveal the exact point.

## Requirements *(mandatory)*

### Functional Requirements

**Public map**

- **FR-001**: DigiPay MUST offer a public page, open without an account and linked from its main navigation and home
  page, showing all published listings (DigiPay stores and approved community places) on an interactive
  world map. "Store" in FR-002 to FR-013 covers both.
- **FR-002**: Visitors MUST be able to move, zoom, search by place or store name, and jump to their own location.
- **FR-003**: Location MUST be requested only when the visitor asks for "Near me". The
  position, and which part of the map is in view, MUST NOT leave the browser, except when "Use my location" places a pin (FR-043), and except that close up the view is known to the
  street map service (FR-042). The view "Near me" chose MUST show no streets until the visitor moves the map or picks a place.
- **FR-004**: Nearby stores MUST be grouped with a count when they would overlap.
- **FR-005**: The page MUST show a list of the same stores as the map, kept in step with it and usable on its own.
- **FR-006**: Selecting a store MUST show its card as described in User Story 1, with directions and a shareable link.
- **FR-007**: If a store's public pay page is on, its card MUST link to it; otherwise no way to pay remotely is offered.
- **FR-008**: Visitors MUST be able to filter by category, accepted currency (DGB, DigiDollar), open now, recently
  paid, and DigiPay stores only, in any combination.
- **FR-009**: The current view, filters and selected store MUST be shareable as a link. A link MUST NOT contain the
  visitor's own location unless they moved the map there and shared it themselves. Opening or reloading a link MUST NOT send
  the map position in it to DigiPay.
- **FR-010**: The page MUST show the number of stores and countries listed, counted from published listings only.
- **FR-011**: The page MUST offer "Surprise me" and the opening globe view as described in User Story 6.
- **FR-012**: The page MUST work on phones, tablets and computers, in light and dark themes, with keyboard and screen
  reader, and MUST respect reduced-motion settings. On phones the map stays visible while results are browsed.
- **FR-013**: When the map, place search or listing data is unavailable, the page MUST behave as described
  in Edge Cases. No payment, checkout or dashboard function may depend on the map.
- **FR-037**: The visitor's browser MUST contact only DigiPay for the map background, place search and everything else on the
  page, except for streets (FR-042), until the visitor opens an outside link such as directions or a store's website. If DigiPay passes a place search or
  address to an outside lookup service, it MUST send only the text, nothing about who asked. The map MUST show
  coastlines, country borders and town names, and credit its data sources.
- **FR-039**: The public page MUST stay closed until the operator opens it. Until then merchants can publish listings, only
  operators can view the page, nothing links to it and no listing data can be fetched by anyone else. Businesses can already be
  sent in (FR-041). The operator MUST be able to close it again, with a plain "not available" message to visitors.
- **FR-040**: The feature MUST run inside DigiPay's existing apps and database, with no new hosted service, storage or paid
  outside service.
- **FR-041**: A public page MUST let an owner add their business without an account, with the fields, limits and operator check of
  FR-030, FR-031 and FR-024. It MUST work while the map is closed, and then MUST NOT tell whether a similar place is
  already listed. It MUST say that DigiPay can't reply, and point to a DigiPay store for owners who want to manage their listing.
- **FR-042**: Zoomed in on a town, the public map MUST show streets, from a free outside service that needs no account and that the
  visitor's browser asks directly. Nothing may be asked of it before that. The privacy page MUST name the service and what it can
  see. When it fails, the simple map, pins and list MUST go on working and the page MUST say so with a way to retry. The maps in the
  dashboard, in the suggestion form and on the review page show streets too, and the forms MUST say where they come from.
- **FR-044**: "Add your business" MUST be usable as soon as its script has loaded, without waiting for a live connection, and MUST NOT lose what
  was typed before. It MUST show a preview of the card. It MAY take a logo and a photo, made small in the browser and cleaned as in R23; they
  MUST be public only with an approved place, and MUST be deleted when the place is rejected, removed or replaced.
- **FR-043**: The merchant's form and the suggestion form MUST offer "Use my location", which asks for the position only when pressed and
  places the pin there. It MUST say when the device may be more than 50 metres off, and the pin MUST stay movable.
- **FR-044**: The card of a place with an exact address, and the forms and the review page once there is a pin, MUST link to street photos in
  Google Street View. Nothing may be loaded from Google before the link is opened. Areas MUST NOT have this link.

**Listing a store**

- **FR-014**: Stores MUST be unlisted by default, including all existing ones. Only the signed-in owner can publish, edit
  or remove a store's listing.
- **FR-015**: A store's listing MUST have a public name (pre-filled from the store), a category from a fixed set, and a
  location. Description, hours, website, phone and the recently-paid mark are optional.
- **FR-016**: Merchants MUST be able to place the location by address lookup or by hand, adjust it, and choose between
  exact address and approximate area (about 1 km). They can also place it where they are (FR-043).
- **FR-017**: For approximate listings, the exact address and point MUST NOT leave the merchant's own dashboard in any
  public form.
- **FR-018**: Merchants MUST see a preview and a clear notice that the listing is public before publishing.
- **FR-019**: Only mainnet stores able to receive payments may be published. A store that stops qualifying MUST leave the
  public map until it qualifies again.
- **FR-020**: A DigiPay store's accepted currencies MUST come from the store's actual settings, not from what the merchant types.
- **FR-021**: The public page MUST expose nothing beyond what was published in the listing: no account identity, receiving
  addresses, keys, payment amounts, counts or times.
- **FR-022**: Removing a listing or deleting its store MUST take it off the public map within 5 minutes and delete the
  location details of a deleted store.

**Quality and safety**

- **FR-023**: A merchant's listing MUST go live as soon as they publish it, without operator approval, once the
  public page is open (FR-039).
- **FR-038**: A DigiPay store's card MUST say that its details come from the merchant and are not verified by DigiPay. New
  listings, and changes to a published listing's name or location, MUST be put on the operator page to be looked over
  while they stay public.
- **FR-024**: A community suggestion MUST NOT be public until the operator approves it. The operator MUST be able to
  correct, approve or reject it, and MUST set its exact position, by address lookup or by hand, or confirm the pin that came with it, before approving.
- **FR-025**: Visitors MUST be able to report a listing with a reason (closed, does not take DGB, wrong place,
  abusive, or "this is my business, please remove it").
  Reports MUST be limited to 5 an hour per visitor and MUST NOT remove a listing on their own. Open reports about the same
  listing for the same reason MUST be merged into one with a count, and the number of open reports MUST be capped.
- **FR-026**: The operator MUST be able to review reports and hide or restore a listing. The merchant MUST see that it
  was hidden and why, and MUST be able to correct it and ask for another look. It MUST stay hidden until the operator
  restores it; editing, removing or recreating the listing for that store MUST NOT make it public again. The operator page MUST
  flag other listings of an account that has a hidden one.
- **FR-027**: Listing text MUST be length-limited and shown as plain text; websites MUST be ordinary secure web links and
  clearly marked as leading outside DigiPay.
- **FR-028**: The recently-paid mark MUST be off unless the merchant turns it on, and follow User Story 4. It counts DGB
  payments only, and MUST change at most once a day, so that it does not reveal when a payment was made.
- **FR-029**: Merchants' listings MUST be re-confirmed as described in User Story 4. Publishing, editing, confirming or a
  completed payment restarts the 6 months. Community places MUST be checked again by the operator every 6 months, and leave
  the public map if not checked within 30 days after that.
- **FR-035**: DigiPay MUST have a private operator page listing waiting suggestions, open reports, new and changed
  merchant listings not yet looked over, community places due for
  a check, and hidden listings (those asking for another look marked), oldest first with a count of each. Only signed-in accounts named in DigiPay's own
  server settings may open it or act on it; anyone else MUST be refused without learning what it holds.
- **FR-036**: Every operator action MUST be recorded with who did it, when and why.

**Community suggestions**

- **FR-030**: Anyone MUST be able to suggest a business without an account, giving its name, address, town, category, accepted
  currency and a link to a public page or post showing that it takes DGB; the business's own website and a pin on the exact spot are optional. A pin far from the town MUST be refused. A
  suggestion without a proof link MUST be refused with an explanation. Suggestions MUST be validated, size-limited,
  limited to 5 an hour per visitor, and checked for duplicates.
- **FR-031**: The form MUST say that only businesses open to the public may be suggested, not private homes, and MUST
  NOT ask for the suggester's identity.
- **FR-032**: Community places MUST be told apart from DigiPay stores on the map, in the list and on the card, by more
  than colour alone, with a note that DigiPay has not verified payments there. They MUST NOT show the recently-paid mark
  or a DigiPay payment link.
- **FR-033**: An owner's DigiPay listing MUST be able to replace a community place as described in User Story 5.
- **FR-034**: If suggestions are unavailable, the form MUST say so and keep what was typed; the rest of the map is
  unaffected.

### Key Entities

- **Store**: the merchant's existing DigiPay store; supplies accepted currencies and whether it can be paid.
- **Listing**: what a merchant publishes about one store: name, category, description, contact details, hours, location,
  exact or approximate display, recently-paid choice, state (draft, published, hidden, lapsed), last confirmation,
  and whether the operator has looked it over.
- **Category**: one of a fixed set, such as food and drink, shopping, services, travel, health, entertainment, other.
- **Community place**: a suggested business without a DigiPay store: name, category, location, accepted currency, proof link,
  state (waiting, approved, rejected, removed, replaced) and date last checked, which decides whether it is still shown. The proof link is shown only to operators.
- **Report**: a reason that a listing is wrong, with how often it was given; belongs to one listing or community place, holds no
  visitor identity.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: 9 out of 10 first-time visitors find a store in a named city and open directions within 30 seconds, without
  help.
- **SC-002**: A merchant with a configured store publishes a listing in under 2 minutes.
- **SC-003**: On an ordinary phone and mobile connection, stores are visible within 3 seconds of opening the page.
- **SC-004**: With 10,000 listed stores, moving the map and changing filters still feel immediate (visible response
  within half a second).
- **SC-005**: No DigiPay store's listing appears without its owner having published it, no community place appears without
  operator approval, and no approximate listing's exact location
  can be found from anything the public page delivers.
- **SC-006**: Every task in User Stories 1 and 3 can be completed by keyboard alone and with a screen reader.
- **SC-007**: Within 3 months of the public page opening, at least 25% of active mainnet stores with a physical location are listed.
- **SC-008**: A visitor with a proof link at hand sends a suggestion in under 1 minute, and 9 out of 10 suggestions are decided within 7 days.
- **SC-009**: 9 out of 10 visitors, shown both kinds of pin, can say which one is a DigiPay store.
- **SC-010**: A visitor's first visit downloads at most 2 MB, and later visits within a month under 200 KB unless listings changed.

## Assumptions

- The page belongs to DigiPay, not the personal wallet; the wallet may link to it later.
- Listings are for places people can visit or that serve an area. Online-only shops are out of scope for now.
- DigiPay stores hold no address today, so every merchant enters one; none is guessed from other data.
- The interface is in English like the rest of DigiPay; merchants may write in their own language.
- Customer reviews, ratings, photos, bookings and paid placement are out of scope.
- The map background ships with the site and needs no extra hosting or storage. Close up, streets come from OpenFreeMap (FR-042),
  which promises no availability.
- The operator page is DigiPay's first. Operators look at it regularly; the dashboard menu shows how much waits, and nothing else notifies them, as DigiPay sends no email.
- Suggestions and reports are kept in DigiPay, visible only to operators, as constitution 1.4.0 allows.
- Checking suggestions and looking over new listings is ongoing work for the operator.
- Importing places in bulk from other directories is out of scope.
- SC-007 is a starting target, to be adjusted once the number of active stores is known.
