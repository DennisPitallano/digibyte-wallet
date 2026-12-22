# Feature Specification: Storefront QR Designer

**Feature Branch**: `045-storefront-qr`

**Created**: 2026-12-23

**Status**: Draft

**Input**: User description: "Help create a page where merchants can generate storefront QR designs for their stores. Using your GOD mode UI/UX skills and others skill that needed, make it modern and easy for printing."

## Clarifications

### Session 2026-12-23

- Q: Should a store's public pay page be off until the merchant turns it on? → A: Yes. It is off for every store until
  the merchant turns it on from the designer; the sign can be printed once it is on.
- Q: Should shoppers be able to add a short note when they enter the amount? → A: Yes, an optional note that shows on
  the payment in the dashboard.
- Q: Where should staff check that a storefront payment has arrived? → A: In the merchant dashboard, where new
  storefront payments appear without reloading the page.
- Q: What kind of file should merchants get when they save a sign? → A: Both a PDF (through the print window) and a
  high-resolution PNG image.
- Q: How many checkouts should one store's pay page allow strangers to start? → A: Strict: 5 a minute per visitor and
  20 a minute per store.
- Q: Should checkouts that shoppers start but never pay show up in the merchant's payments list? → A: Show them while
  open and hide them once expired; a filter still shows them, they send no notifications, and a late payment brings one
  back.
- Q: May the address of an expired, unpaid storefront checkout be used again, so that abandoned checkouts don't push
  later payments out of the wallet's sight? → A: Yes. At most 15 unpaid checkouts are open per store, each expires
  after 10 minutes, and near that limit an expired, unpaid address is reused.

## User Scenarios & Testing *(mandatory)*

### User Story 1 - Print a ready-made QR sign for my store (Priority: P1)

A merchant opens a "Storefront QR" page in their DigiPay dashboard, sees a finished sign already filled in with their
store's name and payment QR code, and prints it on the paper in their own printer. No design work is needed.

**Why this priority**: This is the whole point of the feature. A merchant who only ever does this has a working
"Pay with DigiByte" sign at their counter.

**Independent Test**: Sign in as a merchant with a configured store, open the page, print, then scan the printed sheet
with a phone and check that the payment goes to that store.

**Acceptance Scenarios**:

1. **Given** a store that can receive payments, **When** the merchant opens the page, **Then** a preview of the sign
   with the store name, the QR code and short "how to pay" wording is shown without any design work, along with a button
   to turn on the store's pay page if it is off. Printing and saving become available once it is on.
2. **Given** the preview is shown, **When** the merchant prints, **Then** the paper holds only the sign (no menus,
   buttons or page chrome), at true size, on one sheet, with nothing cut off.
3. **Given** a printed sign, **When** a shopper scans it with a phone camera, **Then** that store's pay page opens.
4. **Given** a store that cannot give each payment its own receiving address, **When** the merchant opens the page, **Then** they are told what
   to set up and are taken there in one step; no printable sign is offered.

---

### User Story 2 - Scan, enter the amount and pay (Priority: P1)

A shopper scans the sign, sees the store's name, types the amount the cashier told them, and gets the usual DigiPay
checkout with its QR code, wallet buttons and live status. The payment appears in the merchant's dashboard.

**Why this priority**: A printed sign is useless without a page behind it, and the merchant needs to know that the
money arrived before handing over goods.

**Independent Test**: Scan a printed sign, enter an amount, pay it, and check that both the shopper's screen and the
merchant's dashboard show it as paid.

**Acceptance Scenarios**:

1. **Given** the store pay page, **When** the shopper enters an amount in the store's currency and continues, **Then**
   they get a checkout for that amount, showing what they will pay before they pay it.
2. **Given** a completed payment, **When** the merchant looks at their dashboard, **Then** it is listed for that store,
   marked as coming from the storefront sign, with amount, time and status.
3. **Given** a store that accepts DigiDollar and lets buyers choose, **When** the shopper checks out, **Then** they can
   pay with DGB or DigiDollar.
4. **Given** an empty, zero, negative or out-of-range amount, **When** the shopper continues, **Then** no checkout is
   created and the reason is shown.
5. **Given** earlier payments to the store, **When** a new checkout opens, **Then** it shows as unpaid until a payment
   for that checkout arrives.
6. **Given** the merchant has turned the store pay page off, **When** a shopper scans its sign, **Then** they see that
   the store is not taking payments this way.
7. **Given** a storefront checkout that expired without payment, **When** the merchant opens the payments list,
   **Then** it is not shown unless they filter for it.

---

### User Story 3 - Pick a format and make it look like my shop (Priority: P2)

The merchant chooses where the sign will go (wall poster, counter card, folding table tent, or small stickers) and
adjusts it: design style, accent colour, headline, short message and their own logo. The preview updates as they type.

**Why this priority**: Shops have different counters, windows and tables. A sign that fits the place and carries the
shop's identity is far more likely to be displayed.

**Independent Test**: Change each option and each format, then print each format and check it matches the preview.

**Acceptance Scenarios**:

1. **Given** the preview, **When** the merchant changes a format, style, colour or text, **Then** the preview shows the
   result immediately.
2. **Given** the sticker format, **When** printed, **Then** the sheet holds several identical copies with cut guides.
3. **Given** the table tent format, **When** printed and folded along the guides, **Then** both faces read upright.
4. **Given** a colour or logo choice that would make the code hard to scan, **When** it is applied, **Then** the code
   itself stays dark on a light background and keeps a clear margin around it.
5. **Given** a very long store name or message, **When** shown, **Then** the text fits or is limited, and never covers
   the QR code or runs off the sheet.

---

### User Story 4 - Keep the design and share the file (Priority: P3)

The merchant saves the sign as a file to send to a print shop, and finds their choices still there the next time.

**Why this priority**: Useful for professional printing and reprints, but the sign already works without it.

**Independent Test**: Save the file, open it on another computer and print it; reload the page and check the choices.

**Acceptance Scenarios**:

1. **Given** a finished design, **When** the merchant saves it, **Then** they can get a PDF or a PNG image, each sharp
   and matching the preview.
2. **Given** earlier choices for a store, **When** the merchant returns on the same device, **Then** those choices are
   restored, separately for each store.

### Edge Cases

- The merchant has several stores: switching store updates the sign, and the store name on it makes mix-ups visible.
- The store's receiving setup changes after a sign was printed: the old sign keeps working and pays the new
  destination, because the sign points to the store, not to an address.
- The store is deleted: its sign leads to a clear "not available" page and no payment can be made.
- Many checkouts are started and never paid (curious scanners or abuse): later payments must still show up in the
  merchant's own wallet.
- The price service is unavailable: the shopper is told, and can enter the amount in DGB instead.
- The shopper pays the wrong amount or pays late: the existing checkout's underpaid, overpaid and expired handling
  applies.
- Test-network store: the sign is clearly marked as a test so it is not put up for real customers.
- Black-and-white printer: the sign stays readable and scannable.
- Browser print settings that drop background colours: the sign still looks intentional and the code still scans.
- US Letter and A4 paper: both print on one sheet without cropping.
- An uploaded logo that is very large, transparent, or not an image: it is resized to fit or rejected with a reason.
- DigiDollar turned off or temporarily unavailable: a printed sign never promises a way to pay that will not work.

## Requirements *(mandatory)*

### Functional Requirements

- **FR-001**: The merchant dashboard MUST offer a "Storefront QR" page for the currently selected store, available only
  to the signed-in owner of that store.
- **FR-002**: The page MUST show a live preview of the finished sign, pre-filled with the store name and sensible
  default wording and style.
- **FR-003**: Merchants MUST be able to choose among at least four formats: full-page poster, counter card, folding
  table tent, and sticker sheet.
- **FR-004**: Merchants MUST be able to choose among at least three design styles, including one that uses very little
  ink and suits black-and-white printers. Merchants MUST be able to add a border around the sign (line, rounded,
  double or corners), or none, which is the default.
- **FR-005**: Merchants MUST be able to set an accent colour, a headline, a short message, and an optional logo of
  their own, and MUST be able to return to the defaults. The middle of the QR code carries the DigiByte logo
  by default; merchants MUST be able to use their own logo there instead, or none.
- **FR-006**: Every sign MUST show the store name, the QR code, brief steps for paying, and a DigiByte mark.
- **FR-007**: The QR code MUST stay scannable whatever the merchant chooses: dark on light, clear margin around it, and
  large enough for the format (at least 3 cm wide on the smallest format).
- **FR-008**: Printing MUST produce only the sign, at true physical size, matching the preview, on A4 or US Letter.
- **FR-009**: Merchants MUST be able to save the design as a PDF, using "Save as PDF" in the print window with short
  instructions on the page, and as a PNG image of the whole sheet at 300 dots per inch or better.
- **FR-010**: The page MUST remember design choices per store on the same device.
- **FR-011**: The sign's code MUST be a web link to the selected store's pay page. It MUST NOT contain an address or
  a fixed amount.
- **FR-012**: The merchant MUST be able to read the link and open the pay page from the designer before printing.
- **FR-013**: The page MUST work on phones, tablets and computers, in light and dark themes, with keyboard and screen
  reader use. The printed sign looks the same whichever theme is in use.
- **FR-014**: If store details cannot be loaded, the page MUST say so and offer a retry, never showing or printing a
  sign for the wrong store.

**Store pay page**

- **FR-015**: The store pay page MUST open without any sign-in, show the store's name, and ask for an amount in the
  store's default currency (US dollars if none is set), with an optional note (such as a name or table number) of up to
  60 characters.
- **FR-016**: Continuing MUST create a normal DigiPay payment for that store and show the existing checkout.
- **FR-017**: No two open payments may share a receiving address, and a payment MUST NOT be confirmed by money sent
  before it was created. Each checkout gets a new address, except as FR-020 allows. Money that arrives late, after the address of an expired, voided or DigiDollar-paid checkout has been
  reused, can confirm the newer checkout: within 3 days of the old checkout's expiry only if both ask for the same amount
  (within 1%), and after that whatever the amount.
- **FR-018**: Storefront payments MUST appear in the merchant's payments list, identified as storefront payments, with
  the same notifications as other payments, and the shopper's note if given. New ones MUST appear in an open payments
  list without reloading the page. An unpaid storefront
  checkout MUST show while it is open and be hidden from the default list once it expires, stay available through a
  filter, and send no notifications. If a late payment arrives within 3 days of expiry, it MUST return to the list and notify as usual; later money still
  reaches the merchant's wallet but does not change the checkout.
- **FR-019**: The pay page MUST allow at most 5 new checkouts a minute per visitor and 20 a minute per store. A shopper
  who is over a limit MUST be told to wait a moment and try again, keeping what they typed.
- **FR-020**: Unpaid checkouts MUST NOT cause later payments to fall outside what the merchant's wallet finds on its
  own. A store MUST have at most 15 open unpaid storefront checkouts, each expiring after 10 minutes. When 15 or more storefront addresses
  past the last paid one are unused, a new checkout MUST reuse the oldest one that is safe to reuse, and takes a new
  address if none is. Only 15 open checkouts make the shopper wait. DigiDollar addresses are never reused, so when the
  store's DigiDollar key has 400 or more in a row that were never paid, new storefront checkouts MUST offer DGB only.
- **FR-021**: A store's pay page MUST be off until its owner turns it on from the designer, and the owner MUST be able
  to turn it off again. While it is off, no checkout can be started through it and the sign cannot be printed or saved.
- **FR-022**: The pay page and its checkouts MUST name the store, not the merchant account. The pay page MUST reveal nothing about the store beyond its name and what is needed to pay (no payment
  history, totals or settings).

### Key Entities

- **Store**: the merchant's shop; supplies the name, network and payment destination.
- **Storefront design**: the merchant's choices for one store (format, style, colour, headline, message, logo).
- **Printed sign**: the physical result; carries the store name and a QR code that stays in use long after printing.
- **Store pay page**: the public page a sign leads to; belongs to one store and can be turned off.
- **Storefront payment**: a normal payment started by a shopper from the pay page.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: A merchant with a configured store can go from opening the page to sending a sign to the printer in under
  1 minute.
- **SC-002**: Every format and style, printed on an ordinary home printer in colour and in black and white, scans on the
  first try with common phones: the poster from 1.5 m, the counter card and table tent from 50 cm.
- **SC-003**: All formats print on exactly the intended number of sheets (one) with nothing cropped, on both A4 and US
  Letter.
- **SC-004**: 9 out of 10 first-time merchants produce a sign they are willing to display without help.
- **SC-005**: A shopper gets from scanning the sign to a checkout ready to pay in under 30 seconds.
- **SC-006**: No checkout is ever shown as paid by a payment made for something else, apart from the late-payment case in
  FR-017.

## Assumptions

- "Merchants" and "stores" mean DigiPay merchant accounts and their stores, so the page belongs in the DigiPay
  dashboard, not in the personal wallet.
- The shopper is told the amount and types it; a storefront sign carries no fixed price.
- The first version requires a store set up with an extended public key, which gives open payments separate addresses.
  Stores with a single fixed address are told how to switch.
- The existing donation button and its tip page stay as they are.
- The first version offers a set of prepared layouts, not a free drag-and-drop editor.
- Saved design choices stay on the merchant's device; syncing them between devices is out of scope.
- Ordering printed materials and multi-language sign wording are out of scope (the merchant can type their own text).
