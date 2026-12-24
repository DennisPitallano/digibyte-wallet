# UI Contract: Send Success Card (`TxSuccessOverlay`)

| Case | Actions shown | Initial focus | Escape / outside tap |
|------|---------------|---------------|----------------------|
| Normal send (`ReturnTo` unset) | Done | Done | Nothing |
| Website payment (`ReturnTo` set) | Return to {host}, Stay in wallet (unchanged) | As today, trapped in the card | Nothing |

- New parameter `OnDone`: raised when Done is pressed.
- New test id: `tx-success-done`. Existing test ids are unchanged.
- The card never closes on a timer.
