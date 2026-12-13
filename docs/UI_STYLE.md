# UI style layer

Shared classes for buttons, cards, text inputs, QR frames and motion. They live in
`src/DigiByte.UI/wwwroot/css/ui.css`, which the wallet and DigiPay both use. The wallet's gallery at
`/test-animations` shows them in every state and both themes.

**Status: defined, not rolled out.** No page uses these classes yet except the gallery. The
rollout order is at the end of this file.

## How it is built

- Plain CSS in `src/DigiByte.UI/wwwroot/css/ui.css`, a Razor Class Library with static assets only:
  the stylesheet, the two self-hosted fonts (Inter, JetBrains Mono) and the Baku poses DigiPay uses.
  - **Who uses it.** The wallet (`DigiByte.Web`) and DigiPay (`DigiByte.Pay.Web`) both reference it.
  - **Where it's served from.** Each app serves the files from its own origin at
    `_content/DigiByte.UI/...`. They are copied in at build time, so neither app loads anything from
    the other while running, and the Content Security Policy is unchanged.
  - **Load order.** `tailwind.css`, then `ui.css`, then the app's own CSS.
  - **What stays in the wallet.** The wallet's `app.css` keeps only wallet-only rules: recovery
    phrase, slide to confirm, card finishes, coin, celebrations, shared-wallet mode, signing room
    and scan panel.
- A change to `ui.css` is a change to both apps. Check it on the wallet's gallery and on DigiPay's
  checkout and dashboard, in light and dark, before release. The class contract is in
  `specs/032-digipay-ui-refresh/contracts/ui-style-contract.md`.
- Every colour, shadow and radius is a `--ui-*` custom property, set once on `:root` (light) and
  once on `.dark`. The component rules have no per-theme copies, so a colour change is one line.
- The classes own colour, shape, depth and motion. Layout stays with Tailwind: add `w-full`,
  `flex-1`, `mt-3`, `p-4` and so on beside them. Do not add Tailwind colour, radius, padding or
  shadow utilities to a button or input that uses these classes: `ui.css` loads after
  `tailwind.css`, so the component class wins and the utility is dead weight.

## Buttons

| Class | Use it for |
| --- | --- |
| `btn-primary` | The one main action on a screen or dialog: Send, Continue, Confirm, Create. At most one per view. |
| `btn-secondary` | The alternative next to a primary (Cancel, Back, Share), or a standalone action that is not the main one. |
| `btn-ghost` | Low-emphasis actions inside a card or row: "Show more", "Download QR", "Replay". No resting background. |
| `btn-danger` | Destructive, hard-to-undo actions: Delete wallet, Remove contact. Pair with a `btn-secondary` Cancel. |
| `btn-sm` | Modifier for any of the four. Compact rows and inline actions. |

Default height is 48px with 16px text; `btn-sm` is 44px with 14px text. 44px is the minimum touch
target, so there is no smaller size.

```razor
<button class="btn-primary w-full" @onclick="Send">Send DGB</button>
<button class="btn-secondary btn-sm" @onclick="Cancel">Cancel</button>
<a class="btn-ghost btn-sm" href="help">Learn more</a>
```

States:

- **Hover** (pointer devices only): primary, secondary and danger lift 1px and deepen their
  shadow; ghost gains a tinted background. Touch screens never get a stuck hover.
- **Pressed**: scales to 98% and swaps the drop shadow for an inset one.
- **Focus**: a 2px ring, offset 2px, shown for keyboard focus only (`:focus-visible`).
- **Disabled**: the `disabled` attribute, or `aria-disabled="true"` on a link. 45% opacity, no
  shadow, no pointer events.
- **Loading**: add `is-loading` or `aria-busy="true"` (prefer the attribute, it is announced).
  A spinner appears before the label and the button stops taking clicks. Change the label too
  ("Sending…") where that helps.

```razor
<button class="btn-primary w-full" aria-busy="@(sending ? "true" : null)" disabled="@(!canSend)">
    @(sending ? "Sending…" : "Send DGB")
</button>
```

`btn-danger` uses red-600 (`#dc2626`), not the red-500 most hand-written danger buttons use
today: white on red-500 is 3.8:1 and fails AA, white on red-600 is 4.8:1.

## Headings

| Class | Use it for |
| --- | --- |
| `page-title` | The one title at the top of a page (`h2`). `PageHeader` uses it. |
| `block-title` | The title of a card, dialog or section. `block-title-lg` for a dialog or a hero block, `block-title-sm` inside a dense card. |
| `section-label` | The small capitals above a group of rows ("Security", "Display"). |

Add only layout beside them (`mb-2`, `text-center`, `px-1`). Colour comes from the theme variables.

## Tabs and choices

```razor
<div class="segmented">
    <button type="button" class="segmented-item" aria-pressed="@(mode == A ? "true" : "false")" @onclick="…">Recovery phrase</button>
    <button type="button" class="segmented-item" aria-pressed="@(mode == B ? "true" : "false")" @onclick="…">Private key</button>
</div>

<button type="button" class="choice" aria-pressed="@(fee == Fast ? "true" : "false")" @onclick="…">Fast</button>
<button type="button" class="choice choice-pill" aria-pressed="…">Received</button>
```

- `segmented` switches between views of the same thing. The selected item is a raised tile.
- `choice` is one of several options (fee speed, PIN or passphrase); `choice-pill` is the rounded
  form for filters. Selected is filled.
- State is the text value of `aria-pressed` (`"true"` / `"false"`), which both styles the control
  and announces it. A bare boolean (`aria-pressed="@flag"`) renders without a value and will not
  be styled.

## Icon buttons

`icon-btn` is a 44px square holding one icon: a close button or a header action.
`icon-btn-primary` is the page's add action (the "+" beside a title). `icon-btn-sm` (36px) is only
for dense rows. Every icon button needs an `aria-label`.

`tools/header-tab-style-rollout.py` applied the headings, tabs, choices and icon buttons, and
reports what it skips: toggles and icon buttons with a colour or position of their own.

## Back button

`back-btn` is the one way back at the top of a page: a chevron and a label in a 44px-high pill.
`Components/Shared/PageHeader.razor` uses it, so most pages get it for free; pages with a header of
their own use the same class. `back-btn-icon` is the chevron alone, for a header that puts the
title beside it, and needs an `aria-label`.

```razor
<button type="button" class="back-btn" @onclick="GoBack">
    <svg aria-hidden="true" …chevron…></svg>
    <span>Back</span>
</button>
```

Negative margins keep the label where the old, smaller text link sat, so adopting it does not
shift a page. A "Back" step inside a multi-step form is not this: use `btn-ghost btn-sm`.

## Cards

| Class | Use it for |
| --- | --- |
| `card` | The standard surface: list rows, settings groups, info blocks. |
| `card-raised` | A surface that sits above the page: hero blocks, dialogs, bottom sheets. Use sparingly; if everything is raised nothing is. |
| `card-interactive` | Add to a `card` that is itself a link or button. Hover lifts it 2px to the raised shadow; it has a press state and a focus ring. |

One radius (1rem), one border and one elevation each. Padding is not included, so add `p-4`
(rows) or `p-5` (blocks).

```razor
<div class="card p-4">…</div>
<a class="card card-interactive p-4 flex items-center gap-3" href="contacts">…</a>
```

The wallet balance card is a separate, deliberate design and is not a `card`. It is drawn as a
closed wallet: `wallet-card` is the body (proportions, corners, a shadow in the wallet's colour),
`wallet-tex-*` is the material (`smooth` leather by default, or pebbled leather, cotton, plastic,
metal), `wallet-strap` is the tab across the right edge, and `wallet-snap` is the metal stud on
it. The snap is a real button, "Lock wallet", and calls `AppState.LockNow()`. The wallet is always
a coloured surface with light text, in both themes.

## Text inputs

```razor
<div class="field">
    <label class="field-label" for="addr">Recipient address</label>
    <input id="addr" class="input" type="text" @bind="address"
           aria-invalid="@(addressError is null ? null : "true")"
           aria-describedby="addr-msg" />
    @if (addressError is null)
    {
        <p id="addr-msg" class="field-hint">Starts with dgb1, D or S.</p>
    }
    else
    {
        <p id="addr-msg" class="field-error">
            <svg …warning icon… aria-hidden="true"></svg>
            <span>@addressError</span>
        </p>
    }
</div>
```

- `input` works on `<input>`, `<textarea>` and `<select>`. 48px high, 16px text (anything smaller
  makes iOS zoom the page on focus).
- **Focus**: the border takes the focus colour and a 3px soft ring appears.
- **Error**: set `aria-invalid="true"` (preferred) or add `input-error`. Always pair it with a
  `field-error` message that carries an icon as well as the red text, so the error does not rely
  on colour alone.
- **Disabled**: the `disabled` attribute.
- Numeric fields (`inputmode="decimal"`, `type="number"`) keep JetBrains Mono from the existing
  rule in `app.css`.
- The border is darker than today's `border-slate-200` on purpose: a field boundary needs 3:1
  against its background (WCAG 1.4.11) and slate-200 on white is about 1.2:1.

`PinInput` and `CredentialInput` have their own layouts and stay as they are.

## QR frame

```razor
<div class="qr-frame">
    <img src="@qrUrl" alt="QR code for your receive address" class="w-44 h-44" />
    <span class="qr-frame-logo"><DigiLogo Size="28" /></span>
</div>
```

White in both themes, so scanners always get a clean quiet zone; in dark it gains a soft blue
halo. The logo slot is optional. Keep the logo under about a fifth of the code's width, or it
eats into the error correction and some phones stop reading the code.

## Motion

| Token | Value | Use it for |
| --- | --- | --- |
| `--motion-fast` | 120ms | Press feedback. |
| `--motion-base` | 200ms | Hover, focus, colour and shadow changes. |
| `--motion-slow` | 360ms | Entrances. |
| `--ease-out` | `cubic-bezier(0.22, 1, 0.36, 1)` | The default curve (already the app's de-facto curve). |
| `--ease-spring` | `cubic-bezier(0.34, 1.56, 0.64, 1)` | A small overshoot, for celebrations only. |

`stagger` on a list container makes its first ten children rise in 40ms apart; later children
arrive together, so a long list never takes more than about 0.75s to settle. It leaves no
transform behind, so dialogs opened from inside a row still cover the screen.

```razor
<div class="stagger flex flex-col gap-2">
    @foreach (var c in contacts) { <div class="card p-3">…</div> }
</div>
```

Under `prefers-reduced-motion: reduce` the lifts, presses, entrance and sheen are switched off.
Colours and shadows still change, instantly. The loading spinner rests as a static ring.

New animations should use these tokens instead of new hard-coded durations.

## DigiDollar vault door and mint screens

Vaults come in four metals, set by the amount held (`DdVaultText.Tier`), one per mint quick pick:

| Metal | Amount |
|---|---|
| Bronze | under $500 (includes the $100 trial) |
| Silver | from $500 (the plain steel) |
| Gold | from $1,000 |
| Obsidian | from $2,500 |

The metal is always written too (a "Gold vault" chip or nameplate), never shown by colour alone.

The metal is display only: it changes nothing about the vault (fee, ratio, unlock date, protection) and isn't on the blockchain. The amounts live in one table, `DdVaultText.Looks`, which the badge and every explanation read. Users are told so (spec 041): the line under the Mint badge (`DdVaultLookNote`), the looks sheet it opens (`DdVaultLooksSheet`, also from the ⓘ next to the name on the vault page), the guide's "Bronze, Silver, Gold and Obsidian vaults" section and a Help question. New text calls them looks, not tiers, so they aren't confused with lock periods.

On the hub, `DdVaultCard` draws each vault as a small safe in its metal:
- a riveted body with two hinges;
- the door in a recessed bay;
- a dark engraved nameplate with the metal, the amount and the state.

Long amounts step the nameplate figure down, so $1,000,000.00 stays on one line, and the state pill may wrap. The vault page opens on the same safe, larger (`dd-safe is-hero`, the 200 px door). The sealing screen after a mint uses the metal of the amount being minted.

`DdVaultStatus` shows a vault's state as a pill: the words with an icon and a colour per state (`DdVaultText.StatusKind`). It's used on the hub card, the vault list and the vault page, with `OnDark` for the nameplate.

| Kind | Colour and icon | Motion |
|---|---|---|
| Confirming | blue, clock | pulses |
| Locked | slate, padlock | none |
| Ready | green, open padlock | glows |
| Opening | amber, arrows | spin |
| Redeemed | violet, check | none |
| Didn't go through | red, warning | none |

All motion stops under reduced motion.

The vault page shows stat tiles, then the time lock (time left in words, a striped bar that turns green once the vault opens, the current and unlock blocks), then explorer rows with short transaction ids.

`DdVaultDoor` draws a vault as a bank-vault door inside a progress ring:
- the frame: a riveted steel frame with hinges;
- the door: eight chrome locking bolts, milled rings, a dial plate, and a spoked handle with ball ends round the DigiDollar logo.

It scales from 44 px rows to the 230 px hero, and below 80 px the rivets, grooves and ticks are dropped. One class per state: `is-confirming`,
`is-locked`, `is-ready`, `is-opening`, `is-redeemed`, `is-expired`, plus `is-closing` for the
sealing screen.

The bolts are out while locked and pull in once the vault can be opened. Opening plays: bolts in, handle turns, door swings on its hinges.

Interaction:
- Hover or focus on the door's link: the handle gives a little and a glint sweeps the face.
- Pressing a locked vault: the handle rattles against the bolts.
- Pressing a ready vault: the handle spins free.
- `Interactive` (the vault page's hero): the door tilts toward a mouse or pen, and a tap tries the handle (`domHelpers.vaultDoor`).
- All of it is decoration only, and it stops under reduced motion. Each door has a text label ("Vault, $1,000, unlocks in 137 days") and the state is
always written next to it, never shown by colour alone.

Its keyframes (`dd-spin`, `dd-close`, `dd-turn`, `dd-open`, `dd-wiggle`) and the mint pieces
(`DdStepBar`, `DdQuoteRing`, `DdSealingSteps`, `DdCoinBurst`) follow the motion tokens above. Under
`prefers-reduced-motion: reduce` each one shows its end state at once. No animation holds up an
action: the next control is usable while it plays. A figure that moved since the last review gets
`dd-changed` (a tint and a dot), and a notice above the slide says in words that the figures changed.

### DigiDollar hub

- **Actions** (`DdActionRow`): Receive, Send, Scan and Mint are drawn like the DGB buttons on Home:
  - a 48 px tile with an 11 px label under it, in a centred row;
  - Mint is a blue tile.
- **Tabs** (`DdHubTabs`):
  - a segmented control whose pill slides to the chosen tab (`--i` of `--n`);
  - an icon on each tab, and the chosen label in brand blue (white in dark theme);
  - the arrow keys, Home and End move between tabs.
- **Oracle panel** (`OracleStatusPanel Collapsible`):
  - folded by default to one row: the title, the price, and the status words;
  - opening it is kept on this device (`dd.oracle.folded` in local storage);
  - folded, it shows the warning instead of the price whenever the oracle is not live;
  - the header is one button with `aria-expanded`, and the status is still announced;
  - only the hub folds it; Analytics shows it open.
- **Loading and errors:**
  - placeholders keep the hub's shape, with the vault cards drawn as safes (`.dd-skel-safe`);
  - when the first load fails and nothing is saved, a card says so with Try again (`DigiDollarViewModel.LoadFailed`);
  - on mint, redeem and the vault page a long wait is explained (`DdSkeleton ExplainSlow`): after 4 s "Checking your wallet with the network…", after 25 s "The network is slow to answer…" with a Back link;
  - the redeem page shows placeholders until the vault list has answered, never "This vault isn't in this wallet" while it is still loading.
- **No vaults yet** (`DdEmptySafe`): an empty silver safe with its door open, linking to mint.
- **Card nameplate:** the 150 px hub card gives the metal alone ("Gold", "OBSIDIANA"), on one line; the vault page's large safe gives the full name ("Gold vault"). "Bóveda de obsidiana" did not fit the small card.
- **Mint shortfall:** said once, by the notice under the card (with Receive DGB); the line under the amount only reports an amount out of range.
- **Ready vaults:** the hub card glows green and carries its own Redeem button, beside the card's link (never inside it). The Home reminder uses the same state pill.
- **Vaults tab:**
  - filter chips, All, Locked, Ready and Redeemed, each with its count (`aria-pressed`);
  - under All, redeemed vaults fold under "History (n)";
  - "Still locked, by metal" lists a swatch, a count and the total for each metal.
- **Activity tab:**
  - filter chips, All, Received, Sent and Vaults (Vaults only where the wallet shows vaults);
  - rows grouped under Today, Yesterday or the date;
  - a redeem burns DigiDollar, so it shows as money out by the amount burned (−$100.00), not as a move between own addresses; the rows add up to the balance;
  - an icon and colour for each type: received green, sent blue, mint amber, redeem violet, failed red. A mint or redeem is recognised from the wallet's vaults (`DdHubView.Kind`);
  - a redeem that burned more than its vault minted carries an amber "Emergency" tag (`DdHubView.IsEmergencyRedeem`).
- **Mint:**
  - the amount is drawn as a field, with a border, a focus ring and a pencil, so it is plain that any amount can be typed;
  - "Type any amount, or pick one:" heads four metal tiles ($100 bronze, $500 silver, $1,000 gold, $2,500 obsidian), each with a coin, the amount and the metal;
  - the chosen tile fills with its metal, and a typed amount leaves no tile chosen;
  - from the latest quote the wallet estimates the most the DGB covers (collateral grows with the amount, the fee doesn't; 2% under, whole dollars). Tiles above it are dashed and say "Needs more DGB". Under a shortfall a button offers "Mint the most you can: $717";
  - a badge beside the label shows the vault's metal as the amount changes.
- **Vault page:**
  - an open vault's time-lock card counts down ("29 d 16 h"), refreshed every 30 seconds from the estimated unlock time. Time left is said once, there;
  - "Add to calendar", in the same card, saves an `.ics` event at that time. The event names no txid, amount or address, since calendars sync to other services.
- **Redeem waiting on the node:** an unreachable, syncing or catching-up node is worded for a redeem ("The redeem waits until it's back"). The review checks again quietly every 20 seconds and appears once the node answers; Try again stays. Only before anything is sent: a redeem that was being sent is never retried on its own.
- **Redeem done:** the DGB coming back counts up from 0 (1.4 s). The sentence below gives the same figure, and the counter is hidden from screen readers.
- **Touch and high contrast:**
  - pressing the vault page's door buzzes once when the vault is locked and twice when it is ready, where the device can vibrate;
  - under forced colours the door, safes, swatches and chips use system colours, and the ready glow becomes a Highlight outline.
- **Not done: a two-column hub on wide screens.** The whole app is drawn in a 480 px column at every size (`MainLayout`), so two columns would mean widening the shell for every page.

## Chosen look

Three looks were compared for the primary button and the card: soft shadow, flat, and gradient
sheen. The owner chose **soft shadow**, which is what `btn-primary` and `card` now are. The other
two were removed from `app.css` and the gallery (they are in the branch history at commit
`197dd73`, with screenshots `*-1-primary-variants.jpg` and `*-3-cards.jpg` in
`docs/media/ui-style/`).

## Slide to confirm

`SlideToConfirm` (in `Components/Shared/`) replaces the final button of an action that cannot be
undone. The owner chose it over a press-and-hold button, which was removed (it is in the branch
history at commit `e0dd75e`, with screenshots `*-6-confirm-controls.jpg`). It is used on Send
(single and batch), DigiDollar send, Consolidate, Digi-ID fund recovery and multisig broadcast.

**Use it only for irreversible actions where coins leave the wallet:** send, batch send,
multisig broadcast, consolidate, Digi-ID fund recovery. **Never for Unlock, and never for routine
confirmations** (saving a setting, closing a dialog, deleting a contact). A deliberate gesture
only protects the user while it is rare; on every dialog it becomes a habit and protects nothing.

```razor
<SlideToConfirm @ref="confirm" Label="Slide to send"
                ActionDescription="@($"Send {amount} DGB to {recipient}")"
                OnConfirmed="SendAsync" />

@code {
    private SlideToConfirm? confirm;

    private async Task SendAsync()
    {
        try { await DoSend(); }
        catch { confirm?.Reset(); throw; }   // unlock the control again if the send failed
    }
}
```

| Parameter | Meaning |
| --- | --- |
| `Label` | Visible text while idle ("Slide to send"). |
| `BusyLabel` | Visible text after confirming. Default "Sending…". |
| `ActionDescription` | What is being confirmed, read by screen readers: include the amount and recipient. |
| `HoldMs` | How long Enter or Space must be held. Default 1000. |
| `Disabled` | Blocks the control. |
| `OnConfirmed` | Raised exactly once. The control then stays locked and busy until `Reset()`. |
| `Reset()` | Method: returns the control to idle. |

How it can be completed:

- **Pointer.** Drag the thumb to the end; releasing before 90% snaps it back.
- **Keyboard.** Tab to the control and hold Enter or Space for `HoldMs`. The thumb travels
  by itself while the key is down. Releasing early cancels. A quick tap does nothing.
- **Screen reader.** A screen reader's "activate" cannot be held, so it is a two-step: the first
  activation announces "Activate again within five seconds to confirm", the second confirms.
- Completion is announced politely ("Confirmed. Sending…") and the control sets `aria-busy`.

The control is 56px high. Place it at least 24px in from the screen edge, so the drag never
starts in the iOS swipe-back zone (inside a `card` on a normal page it is about 48px in).

Under reduced motion nothing travels or fills by itself: the drag or the one-second key hold is
still required, and a held control shows a steady half-tint with "Keep holding…" instead of
progress.

It needs one small script, `domHelpers.beginSlide` in `wwwroot/js/dom-helpers.js`, for
pointer capture. It is self-hosted and the Content Security Policy is unchanged.

## Bottom menu

The owner chose **variant C**, and `Layout/NavMenu.razor` now uses it: Wallet, Activity, a raised
round **Scan** button, **Request**, **More**, styled with the `nav-float*` classes (`nav-float-live`
pins the bar to the bottom of the app column). `MainLayout.razor` reserves room for it with
`main-with-nav`. Icon paths live in `Layout/NavIcons.cs`.

How it stays unconfusing:

- **One Scan.** The centre button is the only app-wide scanner (Home's own Scan button was
  removed), and `Services/ScanRouter.cs` decides where a code goes: a DigiByte
  address or payment request opens Send, a Digi-ID login opens Digi-ID, a multisig proposal opens
  the multisig it spends from, a redeem script opens Import multisig, this wallet's own room
  invite opens the room, and anything else opens nothing and says so. A code is never pasted into
  Send unless it is a valid address, and no other web link is followed.
- **One More.** The More tab is the only More (Home's own More button was removed); its list is
  `Layout/MoreMenu.cs`.
  Digi-ID and Settings are its first two rows because they used to be tabs. The More tab is drawn
  as the current tab on every page its list leads to, and the list marks the current page.
- **Request means the page it opens.** The Payments page is titled "Request a payment", and opens
  straight onto the form when there are no requests to list.
- **Translated.** The menu labels, the More list, the tip and the scan messages come from
  `wwwroot/locales` (`nav.*`, `more.*`, `scan.*`), with the English text as a fallback so the menu
  never shows a raw key.
- **A one-time tip for returning users.** "Digi-ID and Settings moved. They are under More now."
  appears once above the More tab on a device that was in use before; opening More or tapping
  "Got it" dismisses it for good. A wallet created on this menu never sees it.

From 1024px wide the same menu becomes a vertical rail hugging the left side of the app column
(one media query on `nav-float-live`; the pill slides up and down, and the page drops its bottom
padding). Below that, phones and tablets keep the bottom bar. The bar has a glass look: a
translucent fill over blurred content, a light rim and a layered shadow (`--ui-nav-*` tokens).

### Inside a shared wallet (multisig)

While one multisig is open, the menu keeps its shape and its five places but acts on that
multisig (spec 026):

| Place | Personal wallet | Inside a multisig |
|-------|-----------------|-------------------|
| 1 | Wallet | **Overview** (the multisig's dashboard) |
| 2 | Activity | Activity (the multisig's) |
| 3 | Scan | Scan (an address or payment request pays **from this multisig**) |
| 4 | Request | **Pending** (with a count) |
| 5 | More | More |

- **The address decides the mode.** `Layout/ShellContext.cs` is the only place that knows which
  pages are "inside a multisig": `/multisig/{id}` and its `send`, `pending`, `pending/{id}` and
  `activity` pages. The list, Create, Import, the guide and the room's join screen keep the
  personal menu. Deciding from the address means the menu and the page cannot disagree, also
  after a reload or a link straight to a page.
- **Never colour alone.** Three things say which mode it is: a small **name tab** on the bar's
  top edge with a key icon and the multisig's name (`nav-shared-tab`; it sits on the left, clear
  of the raised Scan button), the labels themselves (Overview, Pending), and the **context
  line** on the page (`Components/Multisig/SharedWalletContextLine.razor`): the multisig's name,
  its scheme, and "in *wallet*" with that wallet's colour.
- **One way out.** The context line and the name tab open the switcher
  (`SharedWalletSwitcher.razor`): "Back to *wallet*" first, then the wallet's other multisigs.
  The menu owns the switcher so it opens above the bar; a page asks for it through
  `ShellActions.RequestSwitcher`.
- **No repeats.** A multisig's dashboard does not offer a button for a place the menu already
  has under the same name, so it keeps Send and Receive only.

### On DigiDollar

On every DigiDollar screen (`/digidollar` and the pages under it) the menu acts on DigiDollar
the same way (spec 039), but only while DigiDollar is shown to the active wallet:

| Place | Personal wallet | On DigiDollar |
|-------|-----------------|---------------|
| 1 | Wallet | **Overview** (the hub) |
| 2 | Activity | Activity (DigiDollar's) |
| 3 | Scan | Scan (a DigiDollar address opens DigiDollar Send with it filled in; any amount in the code is ignored) |
| 4 | Request | **Vaults** (with the ready-to-redeem count), or **Receive** while Vaults is hidden |
| 5 | More | More |

- **Name tab.** A "DigiDollar" tab with the DigiDollar mark (`nav-shared-tab nav-dd-tab`) sits
  where the multisig's name tab sits and goes straight back to the wallet's home. Switching
  wallet also ends the mode. The bar takes DigiDollar's blue as its accent.
- **A DGB code leaves DigiDollar.** Scanning a DGB address or request opens DGB Send, with a
  short note that it leaves DigiDollar.
- **No repeats.** The hub has no Overview / Vaults / Activity tab strip and no Scan tile: the
  menu has them, and its Receive tile hides while the menu holds Receive. Its section heading
  stays for screen readers only, and a new section fades in (not with reduced motion).
- **One way out.** The hub has no Back link (`PageHeader ShowBack="false"`): the name tab is
  the way out. Screens below the hub keep Back.
- **Always one place lit.** A screen under a place lights the place it was opened from (`from`),
  else Overview (`DdMenuPlaces.Current`). Until Vaults-or-Receive is known, position 4 is an
  empty, inert slot, so it never flips from Receive to Vaults.
  The place's own screen carries `aria-current="page"`; a screen under it carries
  `aria-current="true"`, styled the same. Changing section moves focus to the section's heading.
- **Seasons.** A seasonal theme does not recolour the lit pill on DigiDollar: it stays blue.
- **Ready vaults from Home.** Home's DigiDollar card shows "*n* ready" when vaults are ready to
  redeem, the same number as Vaults.
- `/settings/digidollar-key` and the help pages keep the personal menu.

### Counts

`nav-badge-count` is live for multisig: `Services/MultisigAttentionState.cs` is the one owner of
"payments that need you" (your signature, ready to broadcast, or a broadcast to retry), worked
out from payments saved on the device with no network call. A payment whose coins were already
spent cannot go through and is left out, once the Pending list or the payment's own screen has
found that out; those pages report it to the service, which remembers it until the app is closed. In the personal menu the count
sits on **More** and on the Multisig row of its list, and on Home's Multisig shortcut; inside a
multisig it sits on **Pending** for that multisig only. On DigiDollar, **Vaults** carries the number of
the wallet's own vaults ready to redeem (`Services/DdMenuState.cs`, read from the saved vault list). `CountBadge.Text` caps it at "99+", and
the count is always in the control's accessible label. `nav-badge-dot` is still unused.

### When the menu steps aside

A page can take the whole screen through `Services/ShellChrome.cs`. Two things use it: the
signing room while it is live or showing its result, so its one button owns the bottom of the
screen, and a sheet opened from inside a page (Add a proposal), so the sheet is not under the
bar. The room's join screen keeps the menu.

### A pinned main button

`sticky-action` (`Components/Multisig/StickyAction.razor`) keeps a screen's one main button at
the bottom of the visible page while the content above it scrolls, and lets it rest in its own
place once the page is scrolled that far. It needs no offset for the menu: it is measured inside
the page's own bottom padding, which already clears the bar. A confirm step takes the button's
place, so it appears where the person just tapped.

The gallery still shows four static previews built by `Components/Dev/NavMenuPreview.razor`, for
comparison:

| Variant | What it is |
| --- | --- |
| A | The previous menu, kept as a baseline. |
| B | Replaced by C. The old five tabs (Wallet, Pay, Activity, ID, Settings) as a floating bar: lifted off the bottom edge, fully rounded ends, soft shadow. The active tab has a filled icon on a small tinted pill (behind the icon only, not the label) that slides between tabs. Badges: a dot (a payment is pending) and a count (a multisig needs your signature). |
| C | **Adopted.** Rearranged in B's style: Wallet, Activity, a raised round Scan button, Request (the old Pay page), More. More opens a list: Digi-ID, Settings, Multisig, Contacts, Consolidate, Analytics, P2P Exchange, Donate, Roadmap. In the desktop rail, Scan is a smaller disc in line with the tabs. |
| C2 | Not adopted. C, keeping ID as a tab in place of Request (Request moves into More). |

The pill takes the active wallet's colour as a tint; the active icon and label use fixed colours,
because a wallet colour can be anything and could not be guaranteed to pass contrast as text.

The previous menu (A) drew inactive labels in slate-400, which is 2.6:1 on the light theme and
fails AA; B and C use slate-600 (7.6:1). Screenshots: `*-7-menu-a-b-c.jpg` and
`*-8-menu-c2-more-sheet.jpg` in `docs/media/ui-style/`.

Still to follow up after adopting C:

- README screenshots and the videos in `docs/media` still show the old five tabs.
- The scan icon inside Send, Contacts and the multisig pages stays each page's own on purpose: it
  fills in that page's field. Only the app-wide Scan uses `ScanRouter`.
- The one-time "moved" tip can be removed a few releases from now.

## Accessibility checks (measured in the gallery)

| Pair | Light | Dark |
| --- | --- | --- |
| Primary button text | 5.6:1 | 5.6:1 |
| Danger button text | 4.8:1 | 4.8:1 |
| Secondary button text | 14.6:1 | 13.3:1 |
| Ghost button text | 7.3:1 | 8.6:1 |
| Input text | 17.9:1 | 18.4:1 |
| Placeholder | 4.8:1 | 7.2:1 |
| Field label / hint / error | 9.9 / 7.2 / 6.2 | 15.0 / 7.2 / 9.7 |
| Input border against field | 3.5:1 | 4.0:1 |
| Focus ring against page | 5.3:1 | 6.1:1 |

Text needs 4.5:1 and boundaries 3:1 for AA. Button heights measure 48px and 44px.

## DigiPay

DigiPay (`src/DigiByte.Pay.Web`) uses this same layer. It loads `_content/DigiByte.UI/css/ui.css` after its
Tailwind build. Its own page layout lives in `src/DigiByte.Pay.Web/wwwroot/css/digipay.css`, built only from
the `--ui-*` tokens. Spec: `specs/032-digipay-ui-refresh`.

**Shared as is:**

- buttons
- cards
- `input` and `field-*`
- headings
- `segmented`
- `icon-btn` and `back-btn`
- `qr-frame`
- `skeleton`
- the Baku bubble
- the fonts

**Added to `ui.css` for DigiPay, with new selectors only, so the wallet is unchanged:**

| Class | Use |
| --- | --- |
| `ui-toast-*` | Notices. Success and info use `role=status` and close after 3 s; warnings and errors use `role=alert` and stay until dismissed. |
| `ui-dialog-*` | Confirmation dialog: focus trap, Escape, focus returns to the opener. |
| `ui-empty-*` | Empty state with an optional Baku pose. |
| `ui-badge-*` | Status badges, tones `neutral`, `info`, `success`, `danger` and `refund`. |
| `ui-banner-*` | Warning and info strips. |
| `ui-skip-link` | The "Skip to main content" link. |

**Where DigiPay differs:**

- **Theme.** DigiPay defaults to Match my device. The wallet defaults to dark. A shop can force light or dark
  on `/pay/*` pages with `?theme=`, which is never saved.
- **Dashboard width.** Lists, tables, charts and logs use a wide area capped at 1280px. Forms (New payment,
  Settings) keep the wallet's 480px column. Navigation is a left rail from 1024px, and the wallet-style
  bottom menu with a raised New payment button below that.
- **POS keypad.** The kiosk keeps its own full-screen layout. It starts dark, and its theme is set behind the
  manager PIN. `.dp-pos` maps its colours onto the light tokens when light is chosen.
- **Shopper pages.** The checkout, receipt and tip page never show Baku. The checkout is prerendered, so the
  amount and QR code arrive in the first HTML.
- **`<select>`.** `select.input` gets its native arrow back, because the shared `input` class removes it.

## Rollout

**Buttons: done for the standard cases.** `tools/button-style-rollout.py` moved 159 hand-written
primary, secondary and danger buttons in 56 files to `btn-primary`, `btn-secondary` and
`btn-danger` (`btn-sm` where the original was a compact button). Run it without `--apply` to see
what it would change. It deliberately leaves these alone, and they are still hand-written:

- buttons whose class is built with a Razor expression (26), such as toggles and tabs;
- icon-only buttons with a fixed size, pills and chips;
- text-only link buttons, which would become taller as `btn-ghost`;
- buttons in a colour of their own (green approve, amber warning, indigo).

**Text fields: done for the standard cases.** `tools/input-card-style-rollout.py … inputs` moved 46
inputs and textareas in 24 files to `input`. Left hand-written: fields inside a composite box (the
amount box with its currency badge, search boxes), PIN and code boxes, fields with an icon inside,
selects (the shared class removes the native arrow and has no replacement yet) and fields whose
class is built with a Razor expression. A composite amount box next to shared fields therefore
still looks slightly different (lighter border, 40px high).

**Cards: done for the standard surface.** `… cards` moved 93 blocks in 25 files to `card`, and
to `card card-interactive` where the block is itself a link or button. Left hand-written: dialogs
and sheets (they would be `card-raised`), blocks with a border colour of their own (warnings,
errors, selected states), and Home's round quick-action tiles.

**QR codes: done.** Every QR code sits in `qr-frame`, including the shared `QrImage` component;
`qr-frame-sm` is the compact frame on the empty-Home card and the sponsor form.

**Slide to confirm: done for Send, DigiDollar send, Consolidate, Digi-ID fund recovery and
multisig broadcast.** Still a tap: broadcasting from the sign-together room (its one headline
button changes role) and signing a PSBT (it ends with the PIN).

Not used anywhere yet: `stagger` and the `field` / `field-label` / `field-hint` / `field-error`
wrappers. The table below lists pages by priority for those.

Converted so far: the bottom menu, and the confirm card of Send (slide to confirm and its Cancel
button). Everything else is still hand-written. Convert one page per commit so each diff is easy to review, and delete
the hand-written class strings as you go. The order below is by expected traffic: it follows the
bottom navigation and the main flows, and is an estimate, not measured usage. The numbers are
rough counts of `<button>` and form elements in each file today.

| # | Page or component | Buttons | Fields | Notes |
| --- | --- | --- | --- | --- |
| 1 | `Pages/Unlock.razor` | 15 | 2 | Every session starts here. PIN boxes stay as they are. |
| 2 | `Pages/Send.razor` + `Components/Shared/TransactionDetailModal.razor` | 36 | 7 | The main money flow; best test of `input` error states. |
| 3 | `Pages/Payments.razor` | 8 | 3 | First `qr-frame` conversion. |
| 4 | `Pages/Settings.razor` | 22 | 3 | Rows become `card card-interactive`. |
| 5 | `Pages/Identity.razor` + `Components/Shared/DigiIdRecoverFunds.razor` | 21 | 3 | |
| 6 | `Pages/Welcome.razor`, `CreateWallet.razor`, `RecoverWallet.razor`, `BackupSeed.razor`, `ImportXpub.razor` | 41 | 12 | Onboarding: seen once per user, but it is the first impression. |
| 7 | `Pages/WalletManagement.razor`, `Contacts.razor`, `Components/Shared/WalletPickerSheet.razor` | 27 | 6 | Uses `btn-danger`. |
| 8 | `Pages/DigiDollar.razor`, `DigiDollarSend.razor`, `DigiDollarReceive.razor`, `Components/DigiDollar/*` | 17+ | 2 | Second `qr-frame`. |
| 9 | Multisig: `MultisigWallets`, `MultisigDetail`, `MultisigCreate`, `MultisigSend`, `MultisigPending`, `MultisigSigningRoom`, `MultisigRoomPage`, `MultisigImport`, `MultisigActivity`, `MultisigGuide`, `PsbtSign`, `Components/Multisig/*` | 150+ | 25+ | The largest block; split into several commits. |
| 10 | `ConsolidateUtxos`, `SpendingLimits`, `Recovery`, `ExportXpub`, `NetworkStatus`, `DevNode` | 30 | 9 | Tools. `ExportXpub` has a QR. |
| 11 | `Help`, `About`, `Sponsors`, `DonationHistory`, `Roadmap`, `Analytics`, `DeploymentInfo`, `Remittance`, `P2PMarketplace`, `Components/Shared/SponsorSubmitForm.razor` | 35 | 15 | Low traffic. |
| 12 | Shared chrome: `PwaInstallBanner`, `PwaUpdateBanner`, `BakuWarningDialog`, `OnboardingWalkthrough`, `GettingStarted`, `BiometricNotice`, `Components/Wallet/WalletProtectionCard.razor` | 26 | 0 | |

**After `feature/first-receive-flow` merges** (these files have unmerged work on that branch, so
converting them now would conflict):

| Page or component | Notes |
| --- | --- |
| `Pages/Home.razor` | Highest traffic of all; do it first once the branch lands. Has a QR dialog. |
| `Pages/Receive.razor` | The main `qr-frame` use. |
| `Pages/Transactions.razor` (Activity) | Good first use of `stagger` on the list. |
| `Components/Wallet/ReceiveEmptyState.razor` | |
| `Components/Shared/FirstReceiveCelebration.razor` | |

When the last page is converted, `press-effect` and `card-hover` in `app.css` have no users left
and can be removed.
