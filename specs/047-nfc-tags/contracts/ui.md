# Contract: screens

Common: one live region announces each state; focus moves to the new step's heading; Cancel is always there while waiting;
errors say what to do next. Motion stops with reduced motion. Works in light and dark.

## When something goes wrong

Both sites use these meanings; the wallet's are in English and Spanish. No technical error text (FR-010).

| State | Says | Next step offered |
|---|---|---|
| `denied` | The browser isn't allowed to use NFC | How to allow it in the site's settings, **Try again**, copy the link |
| `unavailable` | This phone has no NFC, or it is switched off | Check the phone's settings, **Try again**, copy the link |
| `moved` | The tag moved away too soon | Hold it still, **Try again** |
| `retry` | Couldn't read the tag. The phone is still looking | Lift it and hold it still again, or Cancel |
| `unreadable` | The phone couldn't read this tag. It may be held in the wrong place, or be a type that can't hold a link | **Try again**, another tag (the suggested type is named), copy the link |
| `invalid` | This link can't be put on a tag | Reload the page |
| `unknown` | The tag couldn't be written. It may be full or locked | Try another tag, or copy the link |
| `mismatch` | The tag doesn't hold the right link, so it isn't ready | **Write again**. Locking is not offered |
| `stopped`, while writing or checking | Stopped waiting. No tag is reported as ready | **Try again** |
| `different` | That isn't the tag you just wrote. Nothing was locked | **Try again** with the right tag, or **Not now** |
| `stopped`, or any other failure, while locking | The tag works but couldn't be locked. If it was locked before, there is nothing more to do | **Try again**, or **Not now** |

In the wallet's scanner, "copy the link" is left out, the camera and paste stay available, and `unknown` says "The tag
couldn't be read" with **Try again**, because nothing is being written.

## DigiPay: storefront designer, "NFC tag" card

| Situation | Shows |
|---|---|
| Pay page off | "Turn on the pay page first". No write or copy |
| Cannot write here | Copy link, and steps for a tag-writing app |
| Ready to write | Store name, link, tag advice, **Write NFC tag**. A test store shows a warning first |
| Waiting, writing, checking | What to do with the tag, and Cancel. The check may ask to lift the tag and tap again |
| Occupied | "This tag already has something on it": **Replace** or Cancel |
| Ready | "Tag ready". **Lock tag** (recommended) and **Not now**, with the reason. Without lock support, advice instead |
| Lock | Dialog: "Lock this tag for good?" It can never be changed or reused, even by you. Its confirm button starts the lock in the browser's own click (research R2) |
| Waiting to lock | Hold the same tag to the phone again, and Cancel |
| Locked, or Not now | Place it beside the printed sign and check it now and then; **Write another** |
| Another: the tag held up already has the link | "This tag already has this store's link" and nothing was written, not "Tag ready". **Write another**, or **Lock tag** |

The link comes from the same `PayUrl` as the sign. Copying the link for a tag is also off while the pay page is off.

## Wallet: Receive, "Write NFC tag"

Opens a sheet. Not offered for shared wallets or DigiDollar.

1. **Details**: optional amount (DGB or own currency, with the DGB amount shown), optional name with a counter. A name
   over either limit says "This name is too long for a tag. Use fewer characters or emoji." Says that everyone who taps
   it sees the address and name.
2. **Single-address wallets only**: warning that the tag reveals the whole balance and history. **I understand** or Cancel.
3. **Review**: address, DGB amount, name, tag type that fits (or that none of the common types does, and to
   shorten the name), test network note. The address is ready before **Write**
   appears. Where writing is not possible: **Copy payment link** and steps.
4. **Waiting to ready**: as above. Then **Write another copy**, **Done**, and **Lock tag** as a plain link. The
   sheet itself then asks the same question. For a copy, the sheet asks for the next tag. If the one held up already has
   the link, it says that nothing was written instead of "Tag ready".

Also tells the person to keep the recovery phrase for as long as the tag is in use, and that after a restore payments still
arrive but **Write tag again** is not available.

- Too many unused addresses: the existing message, plus that a tag can be written again from its address.
- In **Your addresses**, an address with the tag purpose offers **Write tag again**, starting at step 1 with that address.
- A single-address wallet has no **Your addresses** list. Its sheet says that **Write NFC tag** always uses the same
  address, so that is also how to replace a tag. The restore note about **Write tag again** is left out.

## Wallet: scan panel

- **Tap a tag** appears beside the existing choices only when `canUse` is true and the page allows it (menu and Send).
- Permission is asked only after choosing it. The camera stops first.
- Unknown content: the message appears in the tag view and nothing is copied into the text field.
- A payment for another DigiByte network, from any route: a message in the panel, and nothing is handed on.
- Store link, from a tag, camera, picture or paste: "Open {host}?" with **Open**, in a new tab without access back.

## Wallet: `/pay` without a wallet

Adds: "Already have DigiByte Wallet on this phone? Copy this, open your wallet, tap Scan in the menu, then Paste instead." and
**Copy payment link**.

All wallet text is in `en.json` and `es.json`. DigiPay's dashboard is in English only, as today.
