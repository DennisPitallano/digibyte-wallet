# Merchant map

DigiPay's map of places that take DigiByte (specs/048). This page is for the people who run it. Merchants find help in
DigiPay's own docs under "Merchant map".

**Built so far**: merchants prepare and publish listings, operators review them, visitors find them at `/map`, can
report what is wrong and suggest places without a DigiPay store. The map stays closed to the public until an operator opens it; go through
[Before you open the map](#before-you-open-the-map) first.

## Settings

| App | Variable | Meaning |
|---|---|---|
| Pay.Api | `DigiPay__OperatorAddresses` | Digi-ID addresses of the operators, comma-separated. Empty: nobody is an operator |
| Pay.Api | `DigiPay__AddressLookupUrl` | Address of a Nominatim server for "Find address". Empty (the default): the button isn't shown |
| both | `DigiPay__TrustedClientKey` | Already in use. The same value on both apps, so limits count visitors and not the web server |

No extra service, volume or bucket is needed.

### Becoming an operator

1. Sign in to DigiPay with Digi-ID. The dashboard menu shows the address shortened; point at it to see all of it.
2. Put it in `DigiPay__OperatorAddresses` on Pay.Api and let it restart.
3. "Review the map" appears in the dashboard menu, and `/operator/map` opens. Check with another account that it says "Page not
   found".

The number next to "Review the map" counts everything that waits: suggestions, reports, listings to look over, places due a check, and hidden
listings whose merchant asked for another look. It is read when the dashboard opens. On a phone, a dot on "More" says that something waits.

Only the Digi-ID sign-in counts, never an API key. Whoever has a browser that is signed in as operator can act as one, so sign out on
shared computers. To remove an operator, take the address out and restart.

### Turning on the address lookup

It is off because it uses somebody else's free service, under rules you must agree to follow. Read the
[usage policy of OpenStreetMap's public Nominatim server](https://operations.osmfoundation.org/policies/nominatim/) first. As read on
2026-12-27 it allows at most 1 request a second for the whole application, no searching while someone types, and no
personal data; it asks for a recognisable User-Agent, a visible credit and caching. It can change, and access can be withdrawn at any time.

What DigiPay does: it asks only when the button is pressed, once a second at most, keeps answers for 30 days in memory, sends its own
name and nothing about the merchant, and shows the credit. For "Only the area" it never offers the lookup, because that is often a
home. It can't tell whether an exact address someone types is their home.

The limit of one a second holds for one running copy of Pay.Api. Don't run several copies with the lookup on.

To turn it on, set `DigiPay__AddressLookupUrl=https://nominatim.openstreetmap.org`. To switch to another Nominatim server, change it.
To turn it off, empty it. Merchants can always search for their town and place the pin by hand.

## Looking over listings

A listing is public as soon as its merchant publishes it (once the map is open); operators look at it afterwards. A new name or
location puts it back under "To look over".

- **Looks good**: takes it off the list.
- **Hide**: needs a reason, which the merchant sees. The listing stays hidden whatever the merchant changes, also after deleting it and
  filling it in again.
- **Show it again**: puts it back. If the merchant deleted the details meanwhile, it is a draft.
- **Keep hidden**: answers a request for another look, with a new reason. The merchant can ask again.

"This account has a hidden listing" also counts listings whose store was deleted. For an area listing you see only the area: its
address is private to the merchant.

If a merchant says their store is the same as a community place, you see that place on the listing. **Same place: replace it** takes the
community place off, so only the merchant's listing stays. **Looks good, but another place** keeps both. Compare name and address first: a merchant could
name a competitor's place.

## Suggestions from visitors and owners

Under "Suggestions", oldest first. A suggestion is a business without a DigiPay store, and nobody sees it until you approve it.

They come from "Suggest it" on the map and from the public page `/add-your-business`, where owners add their own business. That page also
works while the map is closed, so you can share it to fill the map before you open it. You can't tell who sent one: check them all the
same way, also when it says it comes from the owner.

1. Open the proof link. It should show publicly that this business takes DigiByte. **It is a link from a stranger**: DigiPay never opens it, so look at
   the address before you do, don't sign in and don't download anything there. Dead, private or about something else: reject.
2. Check that it is a business open to the public, not somebody's home.
3. Look at "Similar name in the same area". "Removed earlier" may mean that its owner didn't want it on the map; the reason says so.
4. **Check and approve**: correct the details, then place the pin with "Find address", on the map, or with coordinates. "Check this spot on
   OpenStreetMap" shows the streets. If something similar is within 200 metres, you are asked once more.
   **"A DigiPay store that shows only its area"**: if it is the same business, reject the suggestion. Its merchant keeps the address private, and
   approving would show it to everyone.
5. **Reject** needs a reason, which only operators see. Rejected ones are deleted after 12 months.

A logo or photo sent along is shown on the card. Approving the place shows it to everyone; **Take the pictures off** deletes only the pictures, and
rejecting or removing the place deletes them too. Take off what isn't the business, shows faces or looks copied.

Each visitor can send 5 an hour, and at most 200 can wait. Beyond that the form says that suggestions aren't possible right now, so clear the list.

**Due a check** lists community places you last checked 6 months ago. **Still right** gives them another 6 months. Without a check they leave the map
30 days later and stay in this list; a check puts them back. **Remove from the map** needs a reason and can't be undone: it has to be suggested again.

## Reports from visitors

Under "Reports" on `/operator/map`, oldest first. Each shows the reason, how often it was given, what
visitors wrote and the listing. The count can be one person: each visitor can send 5 an hour. A report never hides anything by itself.

- **Hide the listing**: the same as above, with a reason the merchant sees. Then close the report.
- **Change the details** and **Remove from the map**: for a community place, for example when it is in the wrong spot or has closed.
- **Done with this report**: closes it. If someone reported the place again after you opened the page, you are shown the new report first.
  After closing, the next report for the same reason starts a new one.

"Someone says it is their business and wants it removed" can't be checked from here, because nobody is asked who they are. For a DigiPay store the merchant
can take it off themselves. Hide it if the listing looks like it was made by somebody else. Remove a community place when in doubt, with "the owner asked"
as the reason: later suggestions of it are then flagged.

DigiPay stores nothing about who reported. Notes are text from strangers: don't open addresses in them. At most 500 reports can be open; beyond
that only repeats of open ones are taken, so clear the list if it grows. Closed reports are deleted after 12 months.

## What happens by itself

Once a day, shortly after midnight UTC, Pay.Api refreshes "Recently paid with DGB" and takes listings off that nobody has edited, confirmed or been paid
at for 6 months and 30 days. The merchant is asked from 6 months on and can put it back with one click. If Pay.Api was down, it catches up when it starts.
A line in its log says how many listings left.

## The record of actions

Every action is stored in `MapOperatorActions` with who, when, what and why.

## Before you open the map

Settings:

- [ ] `DigiPay__OperatorAddresses` is set on Pay.Api. `/operator/map` opens for you and says "Page not found" for another account.
- [ ] `DigiPay__TrustedClientKey` has the same value on Pay.Api and Pay.Web. Without it all visitors together share the limits meant for one, and
  the map stops answering as soon as a few people use it.
- [ ] You have decided about `DigiPay__AddressLookupUrl`. Leaving it empty is fine. If you turn it on, add OpenStreetMap's address search to
  `Privacy.razor` first: it gets the address that is searched for, and DigiPay remembers the answer in memory for up to 30 days.
- [ ] `privacy@dgbwallet.app`, the contact on the privacy page, receives mail.

People and content:

- [ ] Someone looks at the dashboard every few days. The number next to "Review the map" says how much waits; DigiPay sends no message.
- [ ] Merchants were invited, and there are enough listings that the map doesn't look empty. They can publish while it is closed, and owners without a DigiPay store can use `/add-your-business`.
- [ ] Every listing under "To look over" was looked at.

Try it, with "View as operator" while it is still closed:

- [ ] On a real, mid-range phone: stores show within 3 seconds, the map and the filters react within half a second, and the globe turns smoothly.
  This was only measured on a computer.
- [ ] The steps under "By hand" in `specs/048-merchant-map/quickstart.md`, with someone who hasn't seen the map before. They find a store in a
  named town and open directions within 30 seconds, and a merchant publishes a listing within 2 minutes.
- [ ] That person can tell a DigiPay store and a community place apart by their pins.

Then open it at the top of `/operator/map`. If something is wrong, close it the same way: nothing is deleted.

## Opening and closing

The switch is at the top of `/operator/map`. Closing hides every listing from the public and deletes nothing.
While it is closed, "View as operator" shows you the whole map as visitors will see it.

The menu and the home page link to `/map` only while it is open. After switching, or after hiding a listing, it can take about three minutes until
everyone sees the change.

## Cost

Nothing extra to rent: the map runs inside Pay.Api and Pay.Web, with the database they already use. Railway bills what they use, so the map adds a
little to that. Measured with 10,000 made-up listings (specs/048 research R19): a first visit downloads 1.2 MB, a repeat visit 36 KB, Pay.Api
uses about 45 MB more memory (65 MB once someone has searched for a town) and Pay.Web about 45 MB more.

**Estimate: about $1 to $1.50 a month** with 10,000 listings and 1,000 first visits a month, at the [prices](https://docs.railway.com/reference/pricing)
read on 2026-12-27 ($10 a month per GB of memory, $20 per vCPU, $0.05 per GB sent). Nearly all of it is memory, so it hardly grows with visitors: every
further 1,000 first visits send about 1.2 GB, or $0.06. With a few hundred listings it is less. Compare the usage page a month after opening.

### Streets

Close up, the public map shows streets from OpenFreeMap. That costs nothing and sends nothing through Railway, but OpenFreeMap promises no
availability and may stop; the simple map then stays. To depend on nobody, if there is money for it one day: a street map of the world from Protomaps in a Railway bucket, as a layer under the pins. The page, the listings and the API stay as they are.

| Detail | Size | Storage a month |
|---|---|---|
| Larger roads (zoom 12) | 18.0 GB | about $0.27 |
| Main streets (zoom 13) | 36.4 GB | about $0.55 |
| All streets (zoom 14) | 69.6 GB | about $1.05 |

On top come $0.05 per GB sent to visitors, which nobody can predict: moving around a street map downloads far more than today's page. Specs/048 research
R1 has the details; look at the prices again first.

## Map data

| Data | From | Refresh |
|---|---|---|
| Borders | Natural Earth, public domain | `scripts/map/build-map-data.mjs` |
| Countries in the flat view | Natural Earth, public domain; country codes from GeoNames | `scripts/map/build-countries.mjs` |
| Flags | flag-icons, MIT (`images/flags/LICENSE.txt`) | `scripts/map/build-flags.mjs` |
| Photos of Earth on the globe, by day and by night | NASA Earth Observatory (Blue Marble, Black Marble 2016), free to use; the clouds are made by the script | `scripts/map/build-earth.py`, only to change how it looks |
| Town names on the map | GeoNames, CC BY 4.0 | `scripts/map/build-map-data.mjs` |
| Town search and time zones | GeoNames, CC BY 4.0 | `scripts/map/build-places.mjs` |
| Streets close up | OpenFreeMap, from OpenStreetMap (ODbL) and OpenMapTiles | nothing to do: the visitor's browser loads them. Free, without a promise; if it stops for good, take `streets: true` out of `map-page.js` and `pin-picker.js`, and the sentences about it out of the forms and the privacy page |
| Addresses found with "Find address" | OpenStreetMap, ODbL | not stored apart from the listing |

Once a year is enough. `scripts/map/README.md` says how; run them, look at the result on `/map` and commit the files. The
credits are at the bottom of the list on `/map` and must stay there.
