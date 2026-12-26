# Contract: what a tag holds

Exactly one NDEF record of type `url`. No second record, app launch record or text.

| Tag | Link |
|---|---|
| Storefront | `{DigiPay}/pay/store/{storeId}`, the same as the printed sign (specs/045) |
| Personal | `{wallet}/pay#digibyte:{address}[?amount={DGB}][&label={name}]`, as in specs/030 |

- Always `https://` on the released sites. `http://localhost` is also accepted, for development and automated tests only.
  On any other address without https, writing and copying are unavailable.
- A personal link never has `message`, price lock fields or a `return` address. Everything about the payment is after `#`.
- A personal link is made by `PaymentLink.Create` and must read back through `PaymentLink.TryRead` for the wallet's
  network before it is offered.

## Reading in the wallet

| Content | Result |
|---|---|
| The wallet's own payment link, or anything a QR code may hold today | Same as scanning it |
| Official store link (research R10) | Shows the site and **Open** |
| Payment for another DigiByte network | Says so; Send is not opened or filled in |
| Recovery phrase or private key | Never opened or shown; the person is warned |
| Anything else | Nothing opens |

Store ids accept letters, digits, `_` and `-`, 1 to 64 characters.
