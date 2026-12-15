# UI contract: Mint screen while DGB is arriving

Applies on the Amount and Lock steps, real mints and the trial. `{0}` figures are DGB written as the notice writes them today (`Vm.Dgb`).

## Notice

| State | Text (en) | Text (es) | Buttons |
|---|---|---|---|
| Covers | Title "Enough DGB is on its way", then "{0} has arrived and is waiting for a confirmation.", then "Checking every 15 seconds. This updates by itself." | "Ya vienen suficientes DGB", "Han llegado {0} y esperan una confirmación.", "Lo comprobamos cada 15 segundos. Se actualiza solo." | "Change amount" (no "Receive DGB", no "Mint $X instead") |
| Partly | "You need {0} more for this.", its dollar line, "{1} is waiting for a confirmation.", then the "Checking every 15 seconds" line | "Te faltan {0} para esto.", su línea en dólares, "{1} esperan una confirmación.", then "Lo comprobamos cada 15 segundos. Se actualiza solo." | spec 043's; "Receive DGB" asks for the rest + 2% |
| Takes long (Covers or Partly, ≥ 10 min) | adds "This is taking longer than usual. Check the payment with whoever sent it." | "Está tardando más de lo normal. Comprueba el pago con quien lo envió." | unchanged |
| Confirmed | "Your DGB is confirmed — you can mint now." | "Tus DGB están confirmados: ya puedes acuñar." | as when covered |

- In Covers the shortfall's dollar line and the 10-year line are hidden. In Partly the dollar line gives what the remaining shortfall is worth, and the 10-year line shows as in spec 043, on confirmed DGB only (FR-004).
- Look: Covers is a sky box with a clock icon, Confirmed a green box with a check icon (`.dd-note` in `app.css`, plain CSS so it doesn't depend on `tailwind.css` being rebuilt); Partly stays inside spec 043's amber notice. The "Checking" line has the small pulse dot (`.waiting-pulse`, still under reduced motion).
- Under the Lock step's disabled Next (`LockNextReasonKey`): "Waiting for your DGB to confirm" / "Esperando la confirmación de tus DGB" in Covers; spec 042's "Needs more DGB for this lock" otherwise.
- The Confirmed line is in a `role="status"` region so it is read once, politely; nothing moves focus, plays a sound, vibrates or goes to Review.

## Lock tiles (`DdTierPicker`)

| Tile | Visible | Accessible label adds |
|---|---|---|
| short, arriving DGB would cover it | "You have N%" then "Arriving" / "En camino" | "DGB on its way would cover it" / "los DGB en camino lo cubrirían" |
| otherwise | as spec 043 | as spec 043 |

Never "Covered" from arriving DGB. Demo (`DemoMintDisplay`): never "Arriving".

## Help

`help.digidollar.2.a`, step 3, gains (en): "Each lock your DGB doesn't cover says how much of it you have. **Receive DGB** opens Receive with the missing amount filled in, and **Back to mint** returns to your mint. DGB you receive counts once it has a confirmation, usually under a minute, and the Mint screen updates by itself." Spanish to match.
