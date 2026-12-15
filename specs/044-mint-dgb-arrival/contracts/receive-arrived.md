# UI contract: "Your DGB arrived" on Receive

Only when Receive was opened with valid mint details (spec 043 `ReceiveRoutes.Query.MintTarget` not null). Otherwise Receive is unchanged (FR-010).

## When it shows

- Baseline: the incoming transaction ids in the page's first complete history load.
- Every later payment check (15 s, the existing loop): `DdArrival.ArrivedSince(baseline, transactions)`. Shows when `Sats > 0`.

## What it says

| Case | en | es |
|---|---|---|
| title | "Your DGB arrived" | "Han llegado tus DGB" |
| arrived ≥ asked | "{0} arrived." | "Han llegado {0}." |
| arrived < asked | "{0} of {1} arrived." | "Han llegado {0} de {1}." |
| any unconfirmed | adds "Waiting for a confirmation, usually under a minute." | "Esperando una confirmación, normalmente menos de un minuto." |
| button | "Back to mint" (`btn-primary`, same href as spec 043's link) | "Volver a la acuñación" |

- Placed above the QR code so it is seen without scrolling at 360 px.
- `role="status"`, `aria-live="polite"`; the text changes only when the amount or the confirmed state changes, so it is announced once per change (FR-009).
- The page never navigates by itself (FR-008). Spec 043's secondary "Back to mint" link is hidden while the message shows (one way back, not two).
