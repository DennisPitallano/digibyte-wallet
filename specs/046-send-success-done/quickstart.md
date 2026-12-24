# Quickstart: Check the "Sent" Card

## Automated

```powershell
dotnet build src/DigiByte.Web
```

```powershell
dotnet test tests/DigiByte.Wallet.Tests
```

## Layout, without spending funds

Run the web app in Debug, open the animation test page and show the send success preview.

1. The card stays until Done is pressed.
2. At 320 × 480, with Baku fully on, Done can be reached by scrolling.
3. In Spanish the button reads "Listo".
4. Preview the first-payment card at the same size: it still looks right.

## Real send (a small amount, from a wallet you control)

1. Send, wait 60 seconds: the card is still there (SC-001).
2. Press Escape and tap outside: nothing happens. Tab stays on Done.
3. Press Done: Home shows with refreshed balance and history.
4. Send again using only the keyboard, holding Enter until the card appears: the card stays, and a fresh Enter closes it. Repeat with Space.
5. Send from a payment link with a return address: the two existing choices, no Done.
6. Let the wallet auto-lock with the card open: the unlock screen appears.
7. Click the card's text, then press Shift+Tab a few times: focus stays in the card.
8. Send to two recipients: the card shows the total and "to 2 recipients", and Done works the same.
9. If a send shows the "not yet confirmed by peers" note, check it stays readable until Done. It can't be triggered on demand, so note it as not checked if it doesn't appear.
