# Contract: Guide routes, entry points and exits (spec 040)

## Page

`/help/digidollar` is served by `Pages/DigiDollarGuide.razor`.

- It has no `AuthGuard` and no `DigiDollarRouteGuard`, so it opens with no wallet, a locked wallet, or DigiDollar off (FR-003a, FR-012a).
- It is listed in `MainLayout.HiddenNavPaths`, like `/help/multisig`.
- `<PageTitle>` is `dd.guide.page_title`.

## Query parameters

| Param | Values | Effect | Invalid value |
|---|---|---|---|
| `ch` | `basics` \| `mint` \| `numbers` \| `vault` \| `redeem` \| `questions` | scrolls to and focuses `#dd-guide-{ch}` after first render | ignored; the page opens at the top |
| `step` | a step id of that chapter's demonstration (mint: `amount`, `lock`, `review`, `confirm`, `sealing`, `success`; redeem: `ready`, `review`, `confirm`, `opening`, `done`; numbers: `formula`, `tiers`, `health`, `unlock`, `fees`) | the player opens **Paused** on that step; for `numbers`, the matching sub-section is highlighted | ignored |
| `emergency` | `1` | the redeem demonstration opens on its emergency variant | ignored |
| `from` | a base-relative path accepted by `UnlockGate.SafeReturnPath` | Back navigates there | dropped; Back goes to `/help` |

Parsing and link building live in `DigiDollarGuideRoutes` (pure, unit-tested):

```text
GuideLink Parse(string? query)
string For(GuideChapter ch, string? step = null, string? from = null, bool emergency = false)
string ForMintStep(MintStep step, bool trial)           // amount→numbers#formula, lock→numbers#tiers, review→mint#review
string ForRedeemReview(bool emergency, string redeemPath)
```

## Entry points (all open the page; none require DigiDollar to be on)

| Where | Control | Target |
|---|---|---|
| Help page, DigiDollar topic | "Open the DigiDollar guide" link in the topic and its first answer | `/help/digidollar` |
| Help search | the DigiDollar topic matches DigiDollar, mint, redeem, vault, collateral, lock (EN) and acuñar, canjear, bóveda, garantía, bloqueo (ES) | as above |
| DigiDollar hub (`/digidollar`) and DigiDollar menu | "How DigiDollar works" | `/help/digidollar?from=/digidollar` |
| DigiDollar hub mascot tip (`baku.dd.tip.*`) | text invites first-time users; link to the guide | `/help/digidollar` |
| Mint, Amount step | "How is this calculated?" | `/help/digidollar?ch=numbers&step=formula&from=/digidollar/mint?step=amount` |
| Mint, Lock step | "How is this calculated?" | `…?ch=numbers&step=tiers&from=/digidollar/mint?step=lock` |
| Mint, Review step | "How is this calculated?" | `…?ch=mint&step=review&from=/digidollar/mint?step=review` |
| Mint, first open on this device | `DdGuideOfferCard` → Watch | `…?ch=mint&from=/digidollar/mint?step=amount` |
| Redeem review | "How is this calculated?" | `…?ch=redeem&step=review[&emergency=1]&from=<this redeem path>` |

The trial mint passes `trial=1` inside `from`, so it returns to the trial.

## Exits

| Control | Availability (data-model `GuideAvailability`) | Target |
|---|---|---|
| Back | always | `from` if valid, otherwise `/help` |
| "Mint for real" | `Available` | `/digidollar/mint?step=amount`; `AuthGuard` sends a locked wallet to `/unlock?returnUrl=…` and no wallet to `/welcome` |
| "See my vaults" | `Available`, `MintPaused` | `/digidollar/vaults` (same guard behaviour) |
| Either | `Off` | hidden; the banner `dd.guide.off.banner` is shown |
| Either | `NeedsSeedWallet` | replaced by `dd.guide.needsSeed` |

## Guarantees

- No query value is rendered as markup or used as a navigation target without `SafeReturnPath`.
- Opening, reading, playing or leaving the guide never changes the mint draft. Returning to `from` shows the same step and values (FR-005).
- The page makes no network request. (FR-024, "Use today's price", is deferred.)
