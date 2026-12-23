# UI contracts

## `/merchant/storefront-qr` (dashboard section "Storefront QR", group Payments)

- Wide screens: options on the left, sheet preview on the right. Phones: preview first, options below.
- States: loading; load failed with "Try again" (no sign drawn); store has no xpub (explains, links to
  Settings#receive); pay page off (preview, "Turn on pay page", print and save disabled); ready.
- Options: format; style; border (None, Line, Rounded, Double, Corners); accent colour; headline; message; your logo;
  logo in the QR code (DigiByte, My logo, None; "My logo" is disabled until one is uploaded); paper.
- A border takes the accent colour (black in ink saver), and the sign's contents shrink to 92% to make room for it.
- Actions: Print, Save as PDF (opens print with a short "choose Save as PDF" hint), Download PNG, Copy link,
  Open pay page, Reset to defaults, Turn pay page off (confirmation).
- A testnet or regtest store prints "TEST – do not pay" across the sign.
- Printing shows only the sheet. The sheet ignores the app theme.

## `/pay/store/{storeId}` (shopper page)

- Store name, amount field with the currency shown, optional note (60), "Continue". Numeric keyboard on phones.
- Errors appear beside the field and keep what was typed, including after "too many requests" and "busy".
- Off: "This store isn't taking payments this way." Unknown store: the not-found page.
- Same shopper layout and theme picker as `/pay/button`. No Baku.
