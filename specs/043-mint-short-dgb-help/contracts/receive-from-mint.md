# Contract: Receive opened from the Mint notice

## Address

```text
/receive?amount=<DGB>&mint=<dollars>&tier=<1–9>     real mint
/receive?amount=<DGB>&trial=1                       one-hour trial
```

| Parameter | Accepted | Otherwise |
|---|---|---|
| `amount` | invariant digits with optional `.`, ≤ 8 decimals, > 0, ≤ 21,000,000,000, ≤ 24 characters | ignored: no amount, no "from mint" line |
| `mint` + `tier` | $100–$100,000 with ≤ 2 decimals; tier 1–9 | no "Back to mint" |
| `trial` | `1` | no "Back to mint" (unless `mint`+`tier` valid) |

## Receive page behaviour

- Valid `amount`: request panel open, amount set as if typed (shown in the wallet's culture); QR code, Copy and Share carry the payment request.
- Valid `amount` **and** valid mint context: also the line "This is what your DigiDollar mint still needs, with a little extra in case the price moves." under the amount. A valid amount alone (e.g. a shared link) shows neither the line nor "Back to mint".
- Locked wallet: the unlock page carries the whole address, query included, and returns to it. Watch-only wallet: the same page as today with the amount filled in.
- Changing or clearing the amount works as for a typed one. Nothing is saved.
- Valid mint context: a "Back to mint" link to `/digidollar/mint?step=lock&amount=<mint>&tier=<tier>`, or `/digidollar/mint?trial=1&step=amount` for the trial. The target is built by the page, never read from the address.
- No query: Receive exactly as today.
