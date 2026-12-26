# Feature Specification: NFC Tags

**Feature Branches**: `feature/nfc-docs`, `feature/nfc-storefront-tags`, `feature/nfc-personal-tags`, `feature/nfc-scanner` (one per release, FR-028)

**Created**: 2026-12-26

**Status**: Built and live since 2026-12-27. The checks with real phones, real tags and a screen reader are still open, see tasks.md

**Input**: User description: "Spec for all, not only for the storefront": NFC tags for DigiPay storefronts, personal
receive and tip tags, and tapping a tag from the wallet, plus correcting the claim that NFC tap-to-pay already works.

## Background

The README and roadmap list NFC tap-to-pay as done, but no screen offers it. What a web app can do depends on the phone:

| | Android | iPhone |
|---|---|---|
| Tap a tag to open its web link | Yes; newer versions ask first | iPhone XS and later, after tapping a notification |
| Write or read a tag from inside our apps | Chrome only | Not possible |
| Act as a contactless card or a payment terminal | Not possible for a web app | Not possible for a web app |

So tags are written on Android Chrome and can be tapped on most phones. A tag only opens a page: it never pays by itself.

## Clarifications

### Session 2026-12-26

- Q: What should happen when someone whose wallet has only one address (imported from a single private key) wants to make
  a personal NFC tag? → A: Allow it after a clear warning that the tag reveals the wallet's whole balance and history.
- Q: After a merchant writes a storefront tag, how strongly should DigiPay push them to lock it permanently? → A: Show
  locking as the recommended next step after the tag is checked, with a clear "Not now" and the permanent-lock
  confirmation. Personal tags keep locking as a quiet option.
- Q: Should the NFC features ship one at a time as each is ready, or together in one release? → A: Separately, in this
  order: docs correction, storefront tags, personal tags, then tapping in the scanner.
- Q: When someone wants several stickers for the same purpose, such as ten for one market stall, should they all use the
  same address? → A: Yes. "Write another copy" uses the same address; only a new tag gets a new address.

## User Scenarios & Testing *(mandatory)*

### User Story 1 - Put a tap-to-pay tag on my counter (Priority: P1)

A merchant with a printed storefront sign wants shoppers to tap instead of scan. In the storefront designer they choose
"Write NFC tag", hold a blank tag to their phone, and stick it beside the sign. A shopper taps it, sees the store's
name, enters the amount and gets the usual checkout.

**Why this priority**: It works for shoppers on both Android and iPhone, the page behind it already exists, and the tag
stays valid because it points to the store, not to an address.

**Independent Test**: Write a tag for a store, tap it with an Android phone and an iPhone, pay, and check that the
payment appears in that store's dashboard.

**Acceptance Scenarios**:

1. **Given** a store whose pay page is on, **When** the merchant writes a tag on a supported phone, **Then** they are
   told it worked only after the tag has been read back and matches the store's link.
2. **Given** a written tag, **When** a shopper taps it, **Then** that store's pay page opens with the store's name.
3. **Given** a store whose pay page is off, **When** the merchant opens the designer, **Then** writing a tag is
   unavailable until they turn it on, as with printing.
4. **Given** an iPhone, a computer or another unsupported browser, **When** the merchant chooses the NFC option,
   **Then** they get the link to copy and short steps for writing it another way, with no button that cannot work.
5. **Given** a tag that was written and checked, **When** the result is shown, **Then** locking is the recommended next
   step, with a "Not now" choice that leaves the tag working and unlocked.
6. **Given** the merchant chooses to lock the tag, **When** they continue, **Then** they are warned that this is
   permanent and must confirm before it happens.

---

### User Story 2 - Make a tag that pays me (Priority: P2)

A wallet user wants a tip jar, business card or market stall tag. From Receive they choose "Write NFC tag", optionally
set a fixed DGB amount and a short name, and write it. Someone who taps it gets a payment page for that address.

**Why this priority**: Useful without a DigiPay account, but it repeats one address and the iPhone experience is weaker.

**Independent Test**: Write a tag with and without an amount, tap each with a phone that has the wallet and one that
does not, and check the address and amount shown.

**Acceptance Scenarios**:

1. **Given** Receive on a supported phone, **When** the user starts a tag, **Then** it gets its own address, labelled
   as a tag, and they are told that everyone who taps it sees the same address and can look up its payments.
2. **Given** a tag with a fixed amount, **When** it is tapped where the wallet is set up, **Then** Send opens with the
   address and amount filled in, after Unlock if needed, and nothing is sent until the user confirms.
3. **Given** a phone where the tapped link finds no wallet, **When** the page opens, **Then** it shows the address,
   amount and QR code, and explains how to continue in a wallet installed elsewhere on that phone.
4. **Given** an amount entered in a local currency, **When** the user writes the tag, **Then** they are shown the DGB
   amount that will be stored and told that it will not follow the price.
5. **Given** a failed or cancelled write, **When** the user tries again, **Then** the same address is used.
6. **Given** a wallet with only one address, **When** the user starts a tag, **Then** they are warned that anyone who
   taps it can see the wallet's whole balance and history, and nothing is written unless they agree.
7. **Given** a personal tag was just written, **When** the user chooses "Write another copy", **Then** the next tag gets
   the same address, amount and name, and is checked in the same way.

---

### User Story 3 - Tap a tag from the wallet (Priority: P3)

A wallet user already in the wallet's scanner holds their phone to a tag instead of pointing the camera at a code.

**Why this priority**: Android Chrome only, and tapping from outside the wallet already works. It mostly saves a step.

**Independent Test**: Open the scanner on a supported phone and tap a personal tag, a storefront tag, an unrelated web
link and an empty tag.

**Acceptance Scenarios**:

1. **Given** the scanner on a supported phone, **When** the user turns on tag reading and taps a personal tag, **Then**
   the result is the same as scanning a QR code with the same content.
2. **Given** a DigiPay storefront tag, **When** it is tapped, **Then** the user sees which site will open and opens it
   with one more tap.
3. **Given** a tag with any other web link, or unreadable content, **When** it is tapped, **Then** nothing opens and
   the user is told what the wallet understands.
4. **Given** an unsupported browser, **When** the scanner opens, **Then** no NFC option is shown and the camera and
   paste options still work.
5. **Given** tag reading is on, **When** the scanner closes or the page changes, **Then** reading stops.
6. **Given** the menu's scanner or Send, **When** a tag or QR code for another DigiByte network is read, **Then** the
   wallet says so and does not fill in or open Send.

---

### User Story 4 - Read an honest description (Priority: P1)

Someone reading the project's documentation learns what NFC support really exists and on which phones.

**Why this priority**: The current claim is wrong today, and correcting it depends on nothing else.

**Independent Test**: Compare every NFC statement in the documentation with what the released apps do.

**Acceptance Scenarios**:

1. **Given** none of the other stories has shipped, **When** someone reads the README or roadmap, **Then** NFC is listed
   as planned, not as a feature or completed.
2. **Given** a story ships, **When** the documentation is updated, **Then** it says which phones and browsers can write
   a tag and which can tap one, and does not describe it as contactless card payment.

### Edge Cases

- The browser supports NFC but the phone has none, or NFC is switched off: the user is told which to check.
- Permission is refused: the reason and how to allow it are shown, and copying the link still works.
- The tag already holds something: the user is asked before it is replaced.
- The tag is locked, too small, or moved away too soon: nothing is reported as written, and the cause is named when
  it is known.
- Writing succeeds but the check does not match: the tag is reported as not ready, and locking is not offered.
- Locking fails after a good write: the tag is reported as written but not locked.
- A different tag is held up for locking: it is not locked, and the user is told to use the tag they just wrote.
- The phone's screen turns off or the user switches apps while waiting: waiting stops and can be restarted.
- The wallet cannot give out another new address because too many are still waiting for a first payment: the user is told
  why, and can write a copy of an existing tag instead.
- Someone swaps the tag or sticks another on top: the store's name or the payment details are visible before paying,
  and merchants are advised to check their tags now and then.
- A store is deleted or its pay page turned off after its tag was written: the page says so and takes no payment.
- A test-network store or wallet: the tag's page is marked as a test, and the writer is warned first.
- A tag or QR code for another DigiByte network is read from the menu's scanner or Send: the wallet says so and does not
  fill in or open Send. Scanning a QR code doesn't check this today.
- The user deletes the wallet a personal tag belongs to: payments still go to that address, so the tag's instructions
  say to keep the recovery phrase for as long as the tag is in use.
- The wallet is restored from its recovery phrase, or opened on another device: payments to the tag still appear, but its
  label and tag marking do not, because they are kept only on the device that made the tag. The user is told this.

## Requirements *(mandatory)*

### Functional Requirements

**All tags**

- **FR-001**: A tag MUST hold exactly one secure web link to the wallet's or DigiPay's own site, so that it opens on
  phones without either app.
- **FR-002**: A tag MUST NOT hold a recovery phrase, private key, password, PIN, login code or access key, and no
  screen may offer to write one.
- **FR-003**: Tapping a tag MUST never send funds, sign in or approve anything by itself. The existing review and
  confirmation steps apply in full.
- **FR-004**: Writing, reading and locking MUST start only from a user's action, show that the phone is waiting for a
  tag, and be cancellable.
- **FR-005**: Before writing, the user MUST see what will be written in plain words: the store, or the address, amount
  and name.
- **FR-006**: A tag that already has content MUST NOT be replaced without the user's confirmation.
- **FR-007**: Success MUST be shown only after the tag has been read back and matches.
- **FR-008**: Where the browser can lock tags reliably, locking MUST be offered. It MUST be optional, never happen
  automatically, be available only after a successful check, and be confirmed separately with a warning that it cannot
  be undone. For storefront tags it MUST be shown as the recommended next step, with a clear way to skip it; for
  personal tags it MUST be available without being recommended.
- **FR-009**: Where writing is not supported, the user MUST be able to copy the exact link and see steps for writing it
  with another app. Unsupported actions MUST NOT be shown as available.
- **FR-010**: Every failure MUST say what happened and what to do next, without technical error text.
- **FR-011**: The NFC screens MUST work with keyboard and screen reader, in light and dark themes. Wallet wording MUST
  be available in English and Spanish.

**Storefront tags**

- **FR-012**: The storefront designer MUST offer NFC tag writing to the store's signed-in owner, using the same link as
  the printed sign, with no address or amount in it.
- **FR-013**: Tag writing and copying the link for a tag MUST be unavailable while the store's pay page is off.
- **FR-014**: The page MUST advise placing the tag beside the printed sign, so phones without NFC can still scan, and
  MUST explain, where locking is recommended, that anyone with a phone can rewrite an unlocked tag left in public.

**Personal tags**

- **FR-015**: Receive MUST offer tag writing for the personal wallet, with an optional fixed DGB amount and an optional
  name of up to 60 characters. Some emoji take much more room than a letter, so a name made of them may have to be
  shorter; the user MUST be told before writing. The name is public to anyone who taps the tag, and the user MUST be
  told so.
- **FR-016**: Each new personal tag MUST get its own receiving address, labelled as an NFC tag. Retrying a tag or
  writing another copy of it MUST NOT use up another address. A Digi-ID address MUST never be used. A wallet that has
  only one address (imported from a single private key) uses that address, and only after the user agrees to a warning
  that the tag reveals the wallet's whole balance and history.
- **FR-016a**: After a personal tag is written, the user MUST be able to write more copies with the same address, amount
  and name. Later, on the same device, they MUST be able to write a replacement for an address already labelled as an
  NFC tag, entering the amount and name again. The user MUST be told that this is not available after a restore. A
  wallet with only one address needs no separate replacement step: every tag it makes uses that address.
- **FR-016b**: Making a tag MUST NOT replace a name the user already gave the address. The address is still marked as a
  tag's.
- **FR-017**: The user MUST be told that a tag reuses one address and what that means for privacy.
- **FR-018**: A tag MUST NOT carry a time-limited price. An amount in a local currency MUST be stored as a fixed DGB
  amount, shown before writing.
- **FR-019**: Payment details on a personal tag MUST NOT reach the wallet's web host when the tag is tapped.
- **FR-020**: Payments to a tag's address MUST appear in the balance and history like any other, including after the
  wallet is restored from its recovery phrase.
- **FR-021**: The payment page MUST explain, when it finds no wallet, how to pay from a wallet that is installed on the
  same phone but opened separately, as happens on iPhone.

**Tapping from the wallet**

- **FR-022**: On supported phones, the scanner opened from Home, the menu or Send MUST offer tag reading beside its
  existing options, and MUST ask for permission only when the user chooses it.
- **FR-023**: Tag content MUST be treated as untrusted and pass the same checks as a scanned code. A wallet payment link
  MUST behave as it does when scanned, including which wallet pays. In the menu's scanner and Send, a payment for
  another DigiByte network MUST be refused with a message, whether tapped or scanned. Other scanners are unchanged.
  Older-style addresses look the same on the two test networks, testnet and regtest, so those two cannot be told apart;
  mainnet always can.
- **FR-024**: A link to the official DigiPay store pay page MUST be recognised, whether tapped or scanned as a QR code,
  and opened only after the user sees the site and agrees. Look-alike and other web links MUST NOT be opened.
- **FR-025**: Reading MUST stop when a tag is accepted, the scanner closes, or the page is no longer in view.

**Documentation**

- **FR-026**: The README, roadmap and architecture document MUST stop describing NFC tap-to-pay as an existing feature
  until it ships. This correction MUST be deliverable on its own.
- **FR-027**: When a story ships, the documentation MUST state its supported phones and browsers and its limits.

**Release order**

- **FR-028**: The stories MUST be releasable separately, in this order: documentation correction (Story 4), storefront
  tags (Story 1), personal tags (Story 2), tapping from the wallet (Story 3). No release may show an NFC
  feature from a later one, or describe it as anything but planned.

### Key Entities

- **NFC tag**: a small sticker or card that holds one link; it may be blank, written or permanently locked.
- **Storefront tag**: a tag with one store's pay page link; the store decides where payments go.
- **Personal tag**: a tag with a payment link for one address, an optional fixed amount and an optional name. It can have
  several identical copies.
- **Tag address**: the receiving address set aside for one personal tag and its copies, labelled so its payments are
  recognisable. In a wallet with only one address, it is that address.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: A merchant whose pay page is on can write and check a tag in under 1 minute on a supported phone.
- **SC-002**: On every phone in the test set (at least two Android makers and two iPhone models), a written tag opens
  the right page with the right details in 10 out of 10 taps, not counting the phone's own prompts.
- **SC-003**: A shopper gets from tapping a storefront tag to a checkout ready to pay in under 30 seconds.
- **SC-004**: In every failure listed under Edge Cases, no tag is reported as ready when it is not.
- **SC-005**: No tap, on any tag tested, sends funds or signs in without the user's confirmation.
- **SC-006**: No user on an unsupported phone or browser is shown an NFC action that cannot work there.
- **SC-007**: Every NFC statement in the documentation matches the released behaviour.

## Assumptions

- Users buy ordinary writable tags themselves. The help text names a suitable common type; selling tags is out of scope.
- Merchants and wallet users without Android Chrome can use a general tag-writing app with the copied link.
- Storefront tags depend on the store pay page from specs/045-storefront-qr, including its limits and off switch.
- Personal tags reuse the existing payment link and its checks from specs/030-desktop-paste-scan.
- A fixed-amount tag can be paid many times, so it does not create an entry under Your requests or turn "Paid".
- No list of written tags is kept; a personal tag can be found by its address label.
- **To confirm on real phones before Story 2 is built** (Stories 1 and 4 do not wait for it): that payment details in a
  personal tag's link survive a tap on Android and iPhone, and whether Android opens the installed wallet or a browser
  tab. If details are lost on a platform, Story 2 is not offered for that platform, rather than putting them where the
  web host would see them.

### Out of Scope

- Phone-to-phone and terminal payments, and acting as a contactless card. These need a native app.
- A new tag for each sale at the point of sale, because the web app would have to rewrite a physical tag every time.
- Digi-ID sign-in by tag, because each sign-in needs a fresh code.
- Personal DigiDollar tags, because there is no DigiDollar payment link yet. Storefront tags still reach checkouts that
  accept DigiDollar.
- Tags for shared (multisig) wallets' receiving addresses.
- Tags that prove they are genuine or resist copying.
