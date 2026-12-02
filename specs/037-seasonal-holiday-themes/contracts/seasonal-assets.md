# Contract: Seasonal art assets

This is what the art for each season must look like, so it can be dropped in without code changes. Art is the critical path for Drop 1 (research R15). The fallback rules mean the code can ship before every file exists.

## Layout

```text
src/DigiByte.Web/wwwroot/images/seasons/
└── {seasonId}/                       # winter, newyear, birthday, lunar, valentine, halloween
    ├── baku-greeting.webp            # full costumed pose
    ├── baku-idea.webp                # full costumed pose
    ├── baku-celebrating.webp         # full costumed pose
    ├── logo.webp                     # optional, the DigiByte logo in costume (newyear: logo-{year}.webp)
    ├── backdrop-light.webp           # optional, static background texture, light appearance
    └── backdrop-dark.webp            # optional, static background texture, dark appearance
```

## Rules

| Asset | Format | Size | Rules |
|---|---|---|---|
| Full costumed pose | `.webp` with transparency | The matching `images/mascot/poses/{pose}.webp` canvas, plus 20 % empty room on top for hats. At most 60 KB | Re-rendered in the same 3D style as Baku from the prompts in `tools/seasonal-art/PROMPTS.md`, then framed by `tools/seasonal-art/import_renders.py`: his body sits at the same position and scale as in the everyday pose, so swapping images doesn't shift the layout. The costume may go past his outline, but must stay inside the taller canvas |
| Costumed logo | `.webp` with transparency | 288 × 288. At most 60 KB | Generated on a green screen and framed by `tools/seasonal-art/import_logos.py`: the logo's blue ring is found and the image spans 1.5 ring radii each side of its centre (`SeasonCalendar.LogoFrame`), so `DigiLogo Seasonal="true"` puts the ring exactly where the everyday logo's ring is and the hat and scarf overflow around it. Green inside the costume (holly) is kept. A logo that shows a year (New Year's "2027" scarf) is named `logo-{year}.webp` and used only that year. Seasons without one keep the everyday logo |
| Backdrop | `.webp` | Up to 1080 × 1920. At most 120 KB | Low contrast, nothing important within the middle 80 % width. Cards sit on top of it |
| Particle | `.webp` with transparency | Up to 64 × 64. At most 4 KB | Simple shape that still reads at 8–24 px |

- Total new art per season: at most 400 KB, so the offline cache stays small.
- Every file is served from the wallet origin, so no CSP change is needed. `.webp` is already in the service worker's offline list. Don't use `.svg` (it isn't in that list).
- Colours must stay inside the DigiByte palette plus the season's single accent colour:
  - winter: icy white snow, and DigiByte-blue string lights with warm gold glints,
  - newyear: gold,
  - birthday: DigiByte blue and confetti brights,
  - lunar: red and gold,
  - valentine: rose,
  - halloween: pumpkin orange.
- Tools: `tools/seasonal-art/PROMPTS.md` (render prompts), `tools/seasonal-art/import_renders.py` (green-screen keying and framing) and `tools/seasonal-art/make_particles.py` (particles).

## Drop 1 minimum (winter)

The three full costumed poses. Backdrops are optional: without them, the CSS gradient plus the moving layer is the theme. The moving layer (lights, snow, hearts, bats, lanterns, moon) is drawn in CSS and inline SVG in `SeasonalBackdrop.razor`, so it needs no image files.
