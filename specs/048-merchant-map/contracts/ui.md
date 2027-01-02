# UI contracts

## `/map` (public)

**Wide screens**: list on the left (about 380 px), map on the right. **Phones**: map fills the screen, results in a sheet with
three heights (peek, half, full); the map stays visible at peek and half.

| Part | Behaviour |
|---|---|
| Globe / Flat | Two buttons on the map. Flat: Mercator, countries coloured by number of places that fit the filters (none, 1–4, 5–19, 20–99, 100+) with a legend, until zoom 3.8; picking a country shows its places, or says that it has none. `view=flat` in the link. The shapes (163 KB compressed) load only then |
| Opening | Globe as a photo of Earth (day, night lights, clouds) that fades to the simple map from zoom 3.2 to 4.4; simple map with "save data" or when the photos fail. From 768 px up to three cards beside it with a flag, a country and its number of places; below that one card under the globe. They are a shortcut hidden from screen readers; "Countries" in the panel lists them all. A button stops the globe and turns it again, also with reduced motion, because then it was asked for. It opens over Africa and Europe; when no place can be seen from there, facing the country with the most places. Globe turning slowly, "N places in M countries". Any touch, scroll, key or typing stops it for good; it rests after one round and while the tab is hidden. Reduced motion: still. Not when a link or reload asks for a position. Groups fade towards the globe's edge |
| Search box | Store names first, then towns; arrow keys and Enter; Escape clears |
| Near me | Asks for location only when pressed. Refused or failed: "Search for a town instead", focus moves to the search box |
| Streets | From zoom 10.5, up to 17, by themselves. After "Near me" only once the map is moved: "Move the map to see streets. Until then your position stays in this browser." Not available: the simple map with "Some of the map couldn't load" and Retry |
| Filters | Chips: category, DGB, DigiDollar, Open now, Recently paid, DigiPay stores only. Act at once; result count announced to screen readers; "Clear all" when any is on. Any of the chosen categories, and all of the rest. A filter that would change nothing on this map isn't offered |
| Pins | DigiPay store: filled drop. Community place: outlined diamond. Both hold a symbol for the category. Groups: circle with a count. Approximate: soft circle, no point. Close up, name and category stand under it |
| Preview at a pin | For a mouse only: kind, name, new, currencies, open now, recently paid; for several at one spot up to three names. From the list already loaded, so DigiPay isn't asked. Gone with Escape, on leaving and when the map moves; hidden from screen readers, as the list has the same facts. A tap opens the card at once |
| Card | Name, kind, category, address or area, hours with "Open now", currencies, marks, description, contact, Directions, Share, Pay (if offered), Report |
| Background | Country borders, and town names that appear as you zoom in; a scale bar. No streets |
| Directions | Choice of Apple Maps, Google Maps or OpenStreetMap; opens in a new tab. Exact address: also Street View. Approximate: "Goes to the area, not the exact address" |
| Surprise me | On the map itself, so it can be pressed again while a card is open. Flies to a random match in 3.5 seconds and opens its card; never the same twice in a row unless it is the only one. No match: a message. Reduced motion: jumps |
| List of the whole world | With more than 12 places in more than one country, and no filter, search or "Near me": up to three new and three recently paid places, drawn by lot, then the countries and "Show all N places". Close up, the places in view. A country too wide to zoom in on lists its own places |
| List and map together | Pointing at a row, or focusing it by keyboard, shows its pin on the map, also where a group stands for it. Pointing at a pin marks its row and scrolls to it |
| New | On the card and in the list: a store published, or a place suggested, in the last 30 days |
| Few places | Up to 12: a card below the list asks for more, "Know a place that takes DigiByte?". "Surprise me" shows from 4 places. In the flat view a country without places offers "Be the first to add one", which opens the form with towns in that country first |
| After a suggestion | "Share the map" below the thanks, also after "Add your business" while the map is open |
| Suggest a place | "Missing a place? Suggest it" below the list opens a form in a dialog: name, category, address, town (picked from search), currencies, proof link, website, and if they like a pin: "Place a pin" opens a map at the town, "Use my location" puts it where they are. What is typed stays until it was sent. "Is it this one?" offers to show the place or to send anyway |
| Add your business | A page of its own, `/add-your-business`, linked in the footer, on the home page and next to "Suggest it". The same form worded for owners, in the steps Your business, Where it is, Payment, Logo and photo (optional), with a preview of the card beside it (on a phone above the button); it also works while the map is closed. Afterwards it says what happens next, that DigiPay can't reply, and shows the card that was sent. The page itself stays static; only the site menu is live |

**Notes on the card**: store, "Details come from the merchant. DigiPay hasn't verified them." Community place, "Suggested by the
community. DigiPay hasn't verified payments here. Last checked {date}."

**Address of a view**: `/map#q=&cat=food,shopping&cur=dgb,dd&open=1&paid=1&dp=1&at={lat},{lon},{zoom}&id={listing}`. After "Near
me", `at` is left out until the visitor moves the map themselves. Unknown values are ignored. Everything is after `#`, which browsers don't send;
`js/map/link.js` takes it out of the address before Blazor could (research R16). The address bar keeps the view without `at`; a reload finds the
position in the browser's history entry. Share on a card gives only `id`.

**States**

| Situation | Shown |
|---|---|
| Map closed | "The merchant map isn't available." No data, no menu link. A signed-in operator sees the map once the script has checked, marked "Only operators can see this" |
| Listing data fails | Message with Retry; no empty world |
| Borders or town names fail to load | Pins on a plain map, list and filters work, with "Some of the map couldn't load" and Retry |
| No WebGL | List, search and filters, with "This browser can't show the map" |
| Filters match nothing | Nearest match, or "Clear the filters" |
| Linked listing gone | "This place is no longer on the map", rest of the page works |
| No listings at all | "Be the first": link for merchants |

**Keyboard and screen readers**: the list offers everything the pins do; opening a card moves focus into it and closing returns it.
The map has a text label and arrow and +/- keys. Credits for Natural Earth and GeoNames, and for OpenStreetMap (streets and address lookup), OpenFreeMap and OpenMapTiles, are always
reachable; with streets they also stand on the map.

**Rows** of the list start with the store's logo, or the sign of its kind of business (outlined for a community place, as its pin), and end with the
logos of what it takes, also in words for screen readers. The buttons on the map stand in one bar. Credits fold away under the list; the map itself
names its sources as soon as it shows streets.

## Dashboard: "Merchant map" (`/merchant/map`)

Section in `DashboardSections` under Payments, key and slug `map`, not in the phone bottom menu.

1. **Where**: first, exact address or only the area. For an area (often a home) the address is neither asked for nor looked up.
   For an exact address: the address and, only while the lookup is on, "Find address", saying that it sends the address to OpenStreetMap
   and that the pin can be placed by hand. Town search from DigiPay's own list. Pin picker, coordinates to type instead, and for an exact
   address "Check this spot on OpenStreetMap" (new tab; says that it shows them the spot).
2. **About**: name, category (a button each, with the sign of its pin), description, website, phone.
3. **Logo and photo** (optional). The browser makes a picture small (the logo whole on white, the photo cut to 16:9) and it is saved at once; under it stands whether it waits for DigiPay or visitors see it.
4. **Extras** (optional): opening hours; "Recently paid", a switch, off, explaining what visitors will and won't see.

**Preview**: the public card, built by the same code as `/map`, always there with "Everyone will be able to see this": beside the steps and in
view where there is room, otherwise above the button. **Publish** is next, off while something is "Still needed"; Enter in a field never
publishes. Once published: Save, Take off the map. Unsaved changes are said, and the saving bar then stays in view. The heading has the
listing's state and, while visitors can see it, "View on the map".

Banners: what to finish first (test network, no receiving address); map not open yet; hidden, with the reason and "Ask for another
look", or "Asked. Waiting for DigiPay" while a request is open; "Is this still right?" when confirmation is due; lapsed, with "Put it back"; "Is your store already on the map?" with community places nearby. The dashboard's first page points to confirming and lapsed.

## `/operator/map` (operators)

Tabs with counts: Suggestions, Reports, To look over, Due a check, Hidden. Each item shows the card (reports: reason, count and notes), its place on a small map, and
its actions; hide, reject, remove and "Take the pictures off" ask for a reason. New pictures are announced with the item; "Looks good" approves them. A suggestion gets "Find address" and the pin picker; Approve is available once the pin is
set. Proof links open in a new tab without a referrer. "This account has a hidden listing"
is shown where it applies. A switch opens or closes the map, with a confirmation and a "View as operator" link. Others see the
normal "not found" page.
