# Quickstart: checking NFC Tags

## Automated checks

The groups do not depend on each other, so they can run at the same time. Build once first so they don't compete for the
same output files.

```powershell
dotnet build DigiByte.slnx
```

| Group | Command | Covers |
|---|---|---|
| Wallet rules | `dotnet test tests/DigiByte.Wallet.Tests --no-build --filter "Category!=Live"` | Draft, copies, replacement, labels, size, store links, scan rules, locales |
| DigiPay pages | `dotnet test tests/DigiByte.Pay.Web.Tests --no-build` | Card states, pay page off |
| Scripts | `npm test` in `src/DigiByte.Pay.Web`, and in `src/DigiByte.Web` | Shared script with a fake reader; existing scanner |
| Journey | `npx playwright test storefront` in `tests/DigiByte.Pay.E2E` | Write and check with a fake reader; copy fallback without one |

Cases that must exist:

- Script: blank, occupied then replaced, same link, mismatch, each `failed` reason, hidden page, timeout, late event from an
  old session, `different` and nothing locked when another tag is held up for locking, `http` refused except on `localhost`.
- Draft: same address after failure and after reload, none left after success, wrong network dropped, 20-address limit,
  single address only after agreeing.
- Labels: old data without a purpose, rename keeps it, removal clears it.
- Network: in the menu's scanner and Send, a payment for another network is refused from a tag, camera, picture, paste
  and shared screen.
- Store link: look-alike host, other port, `http`, user name in the address, query, fragment, extra path, empty id.
- Personal link: reads back for its network, refused for another, no price lock or message; a name of combined emoji is
  refused over 256 UTF-16 units and reads back at the limit.

## Phone checks

Needs an Android phone with Chrome, an iPhone XS or later, and a few NTAG213 and NTAG215 tags. P1 to P4 use a test page
served on this computer and opened on the phone as `http://localhost`, through USB debugging and Chrome's port
forwarding (`chrome://inspect`), because Chrome treats `localhost` as secure. Nothing is deployed. A tag-writing app is
enough for P5 and P6, which can be done today.

| # | Check | Expected | If not |
|---|---|---|---|
| P1 | Write a blank tag in one hold | Read and write in one tap | Add the second "Write now" tap |
| P2 | Check the tag without lifting it, then after lifting | A read arrives in at least one case | Always ask to lift |
| P3 | NFC off; permission refused; full, locked and non-NDEF tags | A true, useful message each time | Adjust the error list |
| P4 | Lock a tag, then try to rewrite it; try to lock a different tag | Rewrite fails; the other tag is refused and unchanged | Do not offer locking |
| P5 | Tap a personal tag with amount and name, wallet absent | `/pay` shows all details on both platforms | Don't offer personal tags for that platform |
| P6 | Tap the same tag with the wallet installed | Android: Send opens, or a browser tab, noted either way. iPhone: the help text leads to Send | Fix the help text |

Use a small amount or a test network for P6. Never lock a tag you want to keep using.

## End to end

1. **Storefront**: turn on the pay page, write, check, lock. Tap with both phones, pay, see it in the dashboard. Turn the page
   off and tap again: no payment is possible.
2. **Personal**: write a tag, then a copy; both show the same address. Pay one and see it in Activity under the tag's label.
   Restore the wallet from its phrase on a test device and see the payment again, without the tag's label.
3. **Scanner**: tap a personal tag, a store tag, another website's tag, an empty tag and a tag for another DigiByte
   network. The last one is refused with a message.
4. **Unsupported**, before every release from 2 on: on iPhone and desktop, no action is shown that cannot work.
5. **Success criteria**: 10 taps per phone on two Android makes and two iPhone models (SC-002); time SC-001 and SC-003.
