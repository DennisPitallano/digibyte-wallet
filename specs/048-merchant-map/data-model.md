# Data Model: DigiPay Merchant Map

Five new tables, one migration (`AddMerchantMap`). No existing table changes. All times UTC.

## MapListing (one per store)

| Field | Rules |
|---|---|
| Id | `lst_` + random; used in public links, so the store id is not exposed by them |
| StoreId | unique; the row is deleted with the store |
| MerchantId | owner |
| Name | 2 to 60 characters; pre-filled from the store |
| Category | one of the fixed set below |
| Description | optional, up to 280 |
| Website | optional, `https` only, up to 200 |
| Phone | optional, up to 30: digits, spaces, `+ - ( )` |
| Hours | optional; per weekday up to two spans `HH:mm`-`HH:mm`; an end at or before the start means past midnight |
| TimeZone | IANA name; required when Hours is set |
| Country | ISO 3166-1 alpha-2, required |
| Address, Lat, Lon | **private**: what the merchant entered, up to 200 characters |
| Approximate | true = show the area only |
| PublicAddress, PublicLat, PublicLon | **public**: copies of the exact values, or the area name and grid-cell centre |
| ShowRecentlyPaid | off by default |
| RecentlyPaid | set by the daily job; false whenever ShowRecentlyPaid is off |
| PublishedAt | null = draft or removed |
| ConfirmedAt | set by publish, edit and confirm |
| LapsedAt | set by the daily job; cleared only by the merchant |
| HiddenAt, HiddenReason | set by an operator; reason up to 280, shown to the merchant |
| ReviewRequestedAt | merchant asked for another look; one open request at a time; cleared when an operator restores it or keeps it hidden |
| ReviewedAt | null = waiting in the operator queue; cleared on first publish, on a change of name or location, and by a new picture |
| PicturesRefused | why an operator took the pictures off; shown to the merchant, cleared by the next picture |
| ReplacesPlaceId | community place the merchant says is the same one |
| Version | changes on every write; operator actions must send it back |

**Public when**: the map is open, `PublishedAt` is set, `LapsedAt` and `HiddenAt` are null, and the store is on mainnet with a
receiving key or address. Demo stores never qualify.

**Not stored**: accepted currencies and the pay page link are read from the store each time the snapshot is built.

### MapPicture (at most one logo and one photo per listing)

| Field | Rules |
|---|---|
| Id | `pic_` + random; a new picture has a new one |
| ListingId, Kind | `logo` (256 x 256) or `photo` (800 x 450); unique together; deleted with the listing |
| Jpeg | the cleaned file, up to 40 kB (logo) or 120 kB (photo) |
| CreatedAt | |
| ApprovedAt | null = an operator hasn't looked at it, so it isn't public |

### MapPlacePicture (at most one logo and one photo per community place)

| Field | Rules |
|---|---|
| Id | `pic_` + random |
| PlaceId, Kind | `logo` or `photo`; unique together |
| Jpeg | as for MapPicture |

Sent with "Add your business" and never changed, so it needs no approval of its own: public while its place is. Deleted when the place is
rejected, removed or replaced.

### States

```text
draft --publish--> published --remove--> draft
published --6 months + 30 days quiet--> lapsed --restore--> published
published or lapsed --operator hides--> hidden --operator restores--> published
```

- **Hidden is sticky.** Edit and remove work, but `HiddenAt` stays, and publish is refused. Removing a hidden listing clears its
  content and keeps the row. Only an operator restores. If the content was removed, restoring gives a draft.
- **Lapse clock** starts at the latest of `PublishedAt`, `ConfirmedAt` and the store's last completed payment (DGB or DD, not
  simulated). From 6 months the dashboard asks for confirmation; 30 days later the listing lapses.

## MapPlace (community place)

| Field | Rules |
|---|---|
| Id | `plc_` + random |
| Name, Category, Website, Country, Address | as for a listing |
| Town, TownLat, TownLon | chosen by the visitor; used for the duplicate check, not shown as the pin |
| Lat, Lon | the visitor's pin if they placed one, at most 50 km from the town; the operator confirms, moves or sets it; required to approve; shown exactly |
| AcceptsDgb, AcceptsDd | at least one |
| ProofUrl | required, `https`, up to 500; operators only |
| Status | `waiting`, `approved`, `rejected`, `removed`, `replaced` |
| CreatedAt, CheckedAt | public only while checked within 6 months + 30 days |
| RejectedAt | when it was rejected, for the deletion below |
| Version | as above |

Public when the map is open, `Status` is `approved` and the check is recent enough. `removed` rows are kept so that a later
suggestion with a similar name is flagged to operators, with the reason. Rejected rows are deleted 12 months after `RejectedAt`.

**Same place?** Names compared without case, accents or punctuation, in the same town (within 15 km of its
centre) when suggested, and within 200 m when the operator approves. Visitors are asked only about what is public; operators are shown hidden listings and every place that is not rejected as well. Approximate listings are compared by their public point, so the check reveals nothing. For operators the distance is measured from their whole area (0.8 km more) and the answer says `approx`, so that approving the same business doesn't give its private address away.

## MapReport

`Id` (`rpt_`), `TargetId` (listing or place), `Reason` (`closed`, `no_dgb`, `wrong_place`, `abusive`, `owner_removal`),
`Count`, `Notes` (the first 2 and the latest 3, each optional and up to 280), `CreatedAt`, `LastReportedAt`, `ResolvedAt`.
No visitor details. One open report per target and reason: a repeat raises `Count` and `LastReportedAt`. At most 500 open;
repeats of an open one are still counted then. Deleted 12 months after being resolved, or with its
target.

## MapOperatorAction

`Id`, `OperatorMerchantId`, `Action` (`approve`, `correct`, `reject`, `remove`, `replace`, `recheck`, `hide`, `restore`,
`reviewed`, `resolve_report`, `open_map`, `close_map`), `TargetId`, `TargetMerchantId` (null for places), `Reason` (up to 280; required for
`hide`, `reject` and `remove`), `CreatedAt`.
Never changed or deleted. `TargetMerchantId` lets the queue flag an account that has a hidden listing, even after its store is
deleted.

## MapSettings (one row)

`IsOpen` (off by default), `ChangedAt`.

## Categories

`food`, `shopping`, `services`, `travel`, `health`, `entertainment`, `other`.

## Area grid

Rows are 0.01° of latitude (about 1.1 km). In each row the cell width in longitude is widened by the row's latitude, so cells stay
about 1 km wide. The public point is the cell's centre. The result depends only on the location, so it is the same every time.

## Indexes

`MapListing`: `StoreId` (unique), `MerchantId`, `PublishedAt`, `ReviewedAt`. `MapPlace`: `Status`. `MapReport`: `TargetId`,
`ResolvedAt`, and unique `TargetId` + `Reason` where `ResolvedAt` is null. `MapOperatorAction`: `TargetId`, `TargetMerchantId`.
