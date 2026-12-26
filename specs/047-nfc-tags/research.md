# Research: NFC Tags

Sources: [Web NFC specification](https://w3c-cg.github.io/web-nfc/),
[Chrome's Web NFC guide](https://developer.chrome.com/docs/capabilities/nfc),
[Apple background tag reading](https://developer.apple.com/documentation/corenfc/adding-support-for-background-tag-reading),
[Android NFC basics](https://developer.android.com/develop/connectivity/nfc/nfc),
[NXP NTAG21x data sheet](https://nxp.com/docs/en/data-sheet/NTAG213_215_216.pdf). Read 2026-12-26. Parts of the Web NFC
specification were read as a summary, so points marked **(phone)** are confirmed on hardware before being relied on.

## R1. Where the tag code lives

**Decision**: one script, `src/DigiByte.UI/wwwroot/js/nfc.js`, loaded by both sites as `_content/DigiByte.UI/js/nfc.js`.

**Rationale**: both sites already reference `DigiByte.UI`. The flow (read, write, check, lock) has many failure cases that
should be fixed once. The wallet's CSP already allows its own scripts.

**Alternatives considered**: the wallet's existing `nfc.js` (never called, cannot stop, no check or lock); a copy per site
(two places to fix).

## R2. Starting from a real tap

**Decision**: everything slow happens before the button is shown. The wallet has its address ready when the review step
appears. On DigiPay the script handles the button's click in the browser, then reports to the server. That includes the
confirm button in the lock dialog, so DigiPay's `ConfirmDialog` gains an optional way to bind it; other dialogs are
unchanged.

**Rationale**: Chrome starts NFC only in response to a tap on the page. Getting a new address can wait on the network, and
DigiPay's page runs on the server, so doing either between the tap and the start could lose Chrome's permission to start.

**Alternatives considered**: calling the script from the server's click handler (usually fast enough, fails on a slow link).

## R3. Writing without destroying what is on the tag

**Decision**: read first, then act on what is found:

1. Blank (no records, or one "empty" record): write.
2. Already holds exactly this link: go straight to the check result.
3. Anything else: stop and ask. "Replace" starts again, allowed to overwrite.

The write runs from the "tag found" event, so one tap normally does both **(phone)**. The specification says one read
event is delivered during a write; the script ignores it.

**Rationale**: the browser's own "don't overwrite" option fails with the same error name as a refused permission, so the
person could not be told which happened. Reading first can.

## R4. Checking and locking

**Decision**: after writing, ask for one more read and compare it exactly with the link. Only a match is "ready". Locking is a
separate action that reads and compares again, then locks in the same tap **(phone)**. Offered only when the browser has it.

**Rationale**: the browser locks whichever tag is tapped next. Comparing first prevents permanently locking the wrong tag.
The tag's serial number cannot be used: it may be empty or change on every read. A small risk remains if tags are swapped
within the same moment; what is locked was matching a moment earlier.

**Alternatives considered**: trusting a successful write (spec FR-007 forbids it).

## R5. Failures

**Decision**: the script turns browser errors into a short fixed list, and the pages word them
([contracts/nfc-script.md](contracts/nfc-script.md)). A refused permission is told apart by asking the browser for the
`nfc` permission state. An error the script does not know becomes "failed", never a success.

**Rationale**: browser names overlap and change; whether "NFC is switched off" has its own name is not documented
**(phone)**. When unsure, the message names both the missing-hardware and the switched-off case.

**Found on a phone (2026-12-26)**: the first tag tried ended at once as "This kind of tag can't be used". Chrome's source
(`NfcImpl.java`) sends the same `readingerror` for an unsupported tag and for contact lost while reading, without a reason,
and keeps looking for tags. One such event now asks the person to hold the tag there again (`retry`); three in a row end
as `unreadable`, which names both causes. Chrome can use a tag only if Android offers it as `Ndef` or `NdefFormatable`.

## R6. The personal tag's address

**Decision**: use `HandOutRequestAddressAsync`, which payment requests use. Keep one unfinished draft per wallet so that a
retry, even after closing the app, reuses its address. The draft ends once a tag is checked or its link is copied.

**Rationale**: that method already saves the address before showing it, leaves Receive's own address alone, stops at 20
unused addresses so a restore finds them, and never returns a Digi-ID address (those come from separate keys). A
single-key wallet makes it fail with `SingleAddress`, which leads to the warning in FR-016.

**Alternatives considered**: Receive's "new address" (changes the address on show); a list of tags (out of scope).

## R7. Recognising a tag's address later

**Decision**: add an optional purpose, `nfc-tag`, to the stored address label. Renaming keeps it, and so does
clearing the name, which puts back the default "NFC tag".

**Rationale**: the label text can be edited and translated, so it cannot be used as a marker. Older stored labels have no
purpose and read as before. Dropping the purpose with the name (the first version) also hid the address and **Write tag
again**, with no way back.

## R8. What fits on a tag

**Decision**: work out the room a link needs and name the smallest common type that fits. Recommend NTAG215 in the help.

**Rationale**: NTAG213, 215 and 216 hold 144, 504 and 888 bytes. A store link needs about 60 and fits all three. A personal
link with an amount needs about 100; a
60-character plain name brings it to about 165, and a name of 60 simple emoji to about 830. Real capacity is
only known when writing, so this is advice and never blocks.

The payment link reader refuses a name over 256 UTF-16 units. A simple emoji is 2 units, but a combined one, such as a
family, can be 11 units and 75 bytes in the link. So the name has both limits, and a link too big for all three types
says so and suggests a shorter name.

## R9. What an iPhone user sees

**Decision**: `/pay` without a wallet gains one sentence and **Copy payment link**. The person opens their wallet, chooses
Paste / Scan and pastes.

**Rationale**: a tag opens Safari, and a wallet on the Home Screen keeps its data separately, so the page cannot see it. The
wallet's scan panel already accepts this link.

**Alternatives considered**: detecting an installed wallet (not possible from Safari).

## R10. Store links in the wallet

**Decision**: recognise only `{MerchantDashboardUrl}/pay/store/{id}`: same scheme, host and port, a plain id, no user name,
query or fragment. The scan panel shows the site and an **Open** link. Only the menu's scanner (also used from Home) and
Send enable this.

**Rationale**: `MerchantDashboardUrl` is the wallet's existing setting for the official DigiPay site. Handling it in the
panel gives both callers the same behaviour and leaves `ScanRouter`'s rule, that unknown links go nowhere, untouched.

## R11. Local currency amounts

**Decision**: convert with the existing `RequestAmounts.ToDgb` and store DGB only, with no price lock fields.

**Rationale**: a price lock lasts 15 minutes; a tag lasts years. Without a price, only DGB can be entered.
