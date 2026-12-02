# Contract: `<BakuImage>` and outfit resolution

`<BakuImage>` is the only way to draw Baku from now on. It replaces the raw `<img src="@BakuCatalog.PosePath(...)">` in `BakuMessage`, `BakuWarningDialog`, `FirstReceiveCelebration`, `TxSuccessOverlay`, `SourceStatusCards` and `Settings`.

## Parameters

| Parameter | Type | Default | Notes |
|---|---|---|---|
| `Pose` | string | required | A pose id from `images/mascot/poses/` |
| `Class` | string? | null | Size and spacing classes, applied to the outer box (as before on the `<img>`) |
| `ForceEveryday` | bool | false | `BakuWarningDialog` and any Warning or Critical `BakuMessage` set this |
| `Interactive` | bool | false | Enables the snow-globe taps. Set only on the Home and Welcome Baku, through `BakuMessage`'s own `Interactive` parameter, which passes it on |
| `Lazy` | bool | true | `loading="lazy"` |

## Output

- An outer box, `<span class="baku-image" aria-hidden="true">`, positioned relative and sized by `Class`. Baku is decorative everywhere, because the message text carries the meaning, so `alt=""` is kept.
- `Everyday`: one `<img>`.
- `Full`: one `<img>`. A full costumed image is the everyday canvas plus 20 % empty room on top (for hats), so it is
  positioned absolutely at the bottom of the box (`bottom:0; left:0; width:100%`), with the room above overflowing
  upwards. Baku's body lands exactly where the everyday image puts it. The box keeps the everyday image's aspect
  ratio and must not clip overflow upwards.
- Same intrinsic size in every case, so there is no layout shift when the season or the switch changes.

## `BakuOutfitResolver.Resolve(pose, Season? active, bool themesOn, BakuMode mode, bool forceEveryday) → BakuLook`

Rules, applied in this order:
1. `mode == Off` → the component isn't rendered at all (callers already check `ShowsImage`).
2. `!themesOn || active is null || forceEveryday || GuardPoses.Contains(pose)` → `Everyday`.
3. `active.Outfit.FullPoses.Contains(pose)` → `Full`.
4. Otherwise → `Everyday`.

## Failure handling

- An `onerror` on the `<img>` in a `Full` look switches the component to `Everyday` for the rest of its life, so a costume is never half-drawn (FR-015b).
- An `onerror` on the everyday image keeps the existing behaviour of each caller (for example, `BakuMessage` hides the image and keeps the text).

## Snow globe (`Interactive` only)

- Counts taps on the box. Five taps within 3 s, while the active season is `winter` and the 10 s cooldown has passed, adds the class `baku-snowglobe` for 2.5 s. The CSS draws a swirl of 12 flakes around the box.
- Under reduced motion it shows a still frost sparkle for 1.5 s instead.
- Taps never move focus and never trigger any other action.

## Tests (`BakuOutfitResolverTests`)

- Each guard pose → `Everyday`, in every season.
- greeting, idea and celebrating → `Full`, for winter.
- welcome, thinking, approve, open-arms, no-funds and support → `Everyday`, for winter.
- Themes off, no active season, or `forceEveryday` → `Everyday`.
- An unknown pose → `Everyday`.
