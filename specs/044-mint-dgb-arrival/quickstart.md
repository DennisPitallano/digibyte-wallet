# Quickstart: checking spec 044

## Automated

```powershell
dotnet test tests/DigiByte.Wallet.Tests --filter "DdArrival|MintArrival|MintShortHelp|DigiDollarMint"
```

Then the whole project in the background; the only expected failures are the 7 `LiveExplorerBenchmarks` (live explorer).

## By hand

Needs a mainnet wallet that is short for a $100 mint and a second wallet (or an exchange) to send DGB from. Use small amounts. Local setup: see the spec 042/043 notes (clean origin, switch the test wallet to mainnet).

1. **Waiting covers it (US1, FR-002)**: on the Lock step, send enough DGB to cover the picked lock and stay on the screen. Within 15 s the notice says it has arrived and is waiting for a confirmation; no "Receive DGB" or "Mint $X instead"; tiles it would cover say "Arriving"; Next stays disabled.
2. **Confirmed (FR-005, FR-005a)**: wait without touching anything. Within 30 s of the confirmation the lock is covered, Next is enabled, the notice says "Your DGB is confirmed — you can mint now", and a screen reader reads it once.
3. **Partly (FR-003)**: send less than the shortfall. The notice gives the remaining shortfall plus the waiting amount; "Receive DGB" asks for the rest + 2%.
4. **Long wait (FR-002a)**: hard to make on mainnet; covered by the unit test with the clock moved 10 minutes.
5. **Receive (US2)**: from the notice tap "Receive DGB", send part of the amount: "X of Y arrived", waiting line, "Back to mint" as the main button; send the rest: "X arrived". The page never moves by itself. Open plain `/receive` and send: no message.
6. **Help (US3)**: Help → "How do I mint DigiDollar?" in English and Spanish.
7. **360 px, light and dark**: the waiting notice, the "Arriving" tile line and the Receive message fit without overflow.
