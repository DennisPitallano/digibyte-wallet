# Merchant map

DigiPay's map of places that take DigiByte (specs/048). This page is for the people who run it. Merchants find help in
DigiPay's own docs under "Merchant map".

**Built so far**: merchants prepare and publish listings, operators review them, visitors find them at `/map`, and can
report what is wrong. Suggestions for places without a DigiPay store come next. Keep the map closed to the public until someone looks at reports
regularly and there are listings to show.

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

## Reports from visitors

Under "Reports" on `/operator/map`, oldest first. Nothing notifies you, so look regularly. Each shows the reason, how often it was given, what
visitors wrote and the listing. The count can be one person: each visitor can send 5 an hour. A report never hides anything by itself.

- **Hide the listing**: the same as above, with a reason the merchant sees. Then close the report.
- **Done with this report**: closes it. If someone reported the place again after you opened the page, you are shown the new report first.
  After closing, the next report for the same reason starts a new one.

"Someone says it is their business and wants it removed" can't be checked from here, because nobody is asked who they are. For a DigiPay store the merchant
can take it off themselves. Hide it if the listing looks like it was made by somebody else.

DigiPay stores nothing about who reported. Notes are text from strangers: don't open addresses in them. At most 500 reports can be open; beyond
that only repeats of open ones are taken, so clear the list if it grows. Closed reports are deleted after 12 months.

## What happens by itself

Once a day, shortly after midnight UTC, Pay.Api refreshes "Recently paid with DGB" and takes listings off that nobody has edited, confirmed or been paid
at for 6 months and 30 days. The merchant is asked from 6 months on and can put it back with one click. If Pay.Api was down, it catches up when it starts.
A line in its log says how many listings left.

## The record of actions

Every action is stored in `MapOperatorActions` with who, when, what and why.

## Opening and closing

The switch is at the top of `/operator/map`. Closing hides every listing from the public and deletes nothing.
While it is closed, "View as operator" shows you the whole map as visitors will see it.

The menu and the home page link to `/map` only while it is open. After switching, or after hiding a listing, it can take about three minutes until
everyone sees the change.

## Cost

Nothing extra to rent: the map runs inside Pay.Api and Pay.Web. Measured with 10,000 made-up listings (specs/048 research R15): a first
visit downloads 1.2 MB, a repeat visit 28 KB, and Pay.Api uses about 45 MB more memory, 70 MB once someone has searched for a town.

## Map data

| Data | From | Refresh |
|---|---|---|
| Borders | Natural Earth, public domain | `scripts/map/build-map-data.mjs` |
| Town names on the map | GeoNames, CC BY 4.0 | `scripts/map/build-map-data.mjs` |
| Town search and time zones | GeoNames, CC BY 4.0 | `scripts/map/build-places.mjs` |
| Addresses found with "Find address" | OpenStreetMap, ODbL | not stored apart from the listing |

Once a year is enough. `scripts/map/README.md` says how; run them, look at the result on `/map` and commit the files. The
credits are at the bottom of the list on `/map` and must stay there.
