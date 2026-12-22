# Quickstart: validating Storefront QR

## Prerequisites

Testnet store with a testnet xpub. API with `DigiPay:DevSignIn=true`, and the same `DigiPay:TrustedClientKey` on both
apps.

```powershell
dotnet run --project src/DigiByte.Pay.Api --urls http://localhost:5008
```

```powershell
dotnet run --project src/DigiByte.Pay.Web --urls http://localhost:5252
```

## Automated

```powershell
dotnet test tests/DigiByte.Pay.Api.Tests
```

```powershell
dotnet test tests/DigiByte.Pay.Web.Tests
```

Cover: pay page off by default and needs an xpub; limits and the 15-open cap; no address shared by two open
checkouts, including concurrent requests; reuse only of safe storefront addresses (expired or voided unpaid, or DigiDollar-paid) with no transactions; late payment after reuse
with a different amount goes to the old checkout; expired storefront rows hidden and silent; note never in public
responses.

## By hand

1. Storefront QR shows a preview; print is disabled until the pay page is turned on.
2. Print each format on A4 and US Letter, colour and black and white: one sheet, nothing cut, sizes as in research R9.
3. Scan the poster from 1.5 m and the card from 50 cm with a phone camera.
4. Fold the table tent: both faces upright.
5. Download PNG: matches the preview, about 300 dpi.
6. Enter an amount and a note, pay on testnet: the dashboard lists it without reloading, and staff see the note.
7. Six checkouts in a minute: the sixth asks to wait and keeps the input.
8. Turn the page off and scan again: the off message.
9. Time it: from scanning the sign to a checkout ready to pay takes under 30 seconds.
