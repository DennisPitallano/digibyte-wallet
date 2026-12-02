"""Writes tools/seasonal-art/PROMPTS.md: image prompts for re-rendering Baku in each season's costume (spec 037).

Edit the blocks below and re-run:  python tools/seasonal-art/make_prompts.py
"""
from __future__ import annotations

import os

HERE = os.path.dirname(os.path.abspath(__file__))

LOCK = (
    "Use the attached image as the exact character reference and edit it: add a costume to this character, and "
    "change nothing else. Keep Baku identical: the same baby dragon with dark navy-blue glossy skin, bright blue "
    "belly plates with the DigiByte \"D\" logo on the chest, glowing cyan circuit-line patterns on his head, arms "
    "and tail, light-blue translucent wings with cyan circuit veins, big blue eyes, small horns and ears, and the "
    "same proportions. Keep the same pose, hands, facial expression, camera angle, framing and size in the frame. "
    "Keep the same soft studio lighting with the cyan rim glow and the same glossy 3D animated-film render quality. "
    "The costume must be part of the same 3D render: real fabric or material with visible texture, lit by the same "
    "lights, casting soft shadows on him, and fitting his body naturally (hats sit on top of his head between or "
    "beside his horns and never cover his eyes). Leave a little empty space above his head so a hat fits in the "
    "frame. Transparent background (PNG with alpha), no floor, no ground shadow, no text, no watermark, no extra "
    "characters or objects."
)

NEGATIVE = (
    "2D, flat, sticker, cartoon outline, drawing, different character, different colors, different pose, extra "
    "limbs, extra fingers, text, letters other than the D logo, watermark, background, floor, cropped head, hat "
    "covering eyes, scary, realistic animal"
)

# id, name, costume, held item (used only in poses with a free hand)
SEASONS = [
    ("winter", "Winter Holidays (1 to 30 December)",
     "a red velvet Santa hat with a white fur trim and a white pom-pom, worn on top of his head; and a short red "
     "velvet Santa coat with white fur trim on the collar, cuffs and front edges, worn open so his blue belly and "
     "the DigiByte \"D\" logo stay visible.",
     "He also holds a small wrapped gift box in DigiByte blue with a white ribbon."),
    ("newyear", "New Year (31 December to 2 January)",
     "a gold glitter cone party hat with a gold tinsel pom-pom, worn on top of his head; and a gold-and-blue "
     "patterned brocade vest with a gold bow tie, worn open so the DigiByte \"D\" logo stays visible.",
     "He also holds a lit gold sparkler with small warm sparks, held safely away from his face."),
    ("birthday", "DigiByte's birthday (10 January)",
     "a rainbow-striped cone party hat with a colourful pom-pom, worn on top of his head; and a colourful "
     "patterned party vest in blue, red and gold with a small bow tie, worn open so the DigiByte \"D\" logo stays "
     "visible.",
     "He also holds a small cupcake with blue frosting and one lit candle, and a small wrapped gift."),
    ("lunar", "Lunar New Year (7 days from the first day)",
     "a round red-and-gold Chinese cap with a gold brim and a knot button on top; and a red silk Tang jacket with "
     "gold dragon embroidery and gold frog buttons.",
     "He also holds a red envelope (hongbao) with a gold pattern."),
    ("valentine", "Valentine's Day (12 to 14 February)",
     "a small red top hat with white lace and a little red heart, worn on top of his head; and a red-and-pink "
     "heart-patterned vest with white lace trim, worn open so the DigiByte \"D\" logo stays visible.",
     "He also holds a small red Valentine's card with a heart on it."),
    ("halloween", "Halloween (25 to 31 October)",
     "a friendly black witch hat with an orange band, worn on top of his head with the brim above his eyes; and a "
     "short black tattered cape with an orange bow tie and a black vest with small cute Halloween patterns "
     "(pumpkins, ghosts, bats). Cute, never scary.",
     "He also holds a small smiling jack-o'-lantern candy bucket."),
]

# id, description of the everyday pose, where a held item may go (None: hands stay as they are), required
POSES = [
    ("greeting", "standing in three-quarter view, left hand on his hip, right hand raised beside him palm up as if "
     "presenting, closed-mouth smile", None, True),
    ("idea", "pointing up with his right index finger, a glowing cyan lightbulb with circuit lines floating "
     "above-right of him, open happy smile", None, True),
    ("celebrating", "both arms raised high in celebration, big open-mouth smile, cyan and blue confetti around him",
     None, True),
    ("welcome", "facing forward, both arms held out low at his sides with palms open, gentle smile",
     "in his left hand (the hand on the viewer's right), held low", False),
    ("thinking", "scratching the back of his head with his right hand, the other arm down, a thoughtful smile",
     None, False),
    ("approve", "one hand making an OK sign near his chest, a small round \"ooh\" mouth, impressed", None, False),
    ("open-arms", "facing forward with both arms open wide, big happy smile, wings spread",
     "in one open hand, without closing his arms", False),
    ("no-funds", "left hand on his hip, right hand held out palm up in a gentle shrug, soft smile",
     "resting on his open, palm-up right hand", False),
    ("support", "wearing his support headset with a microphone, arms crossed, confident smile", None, False),
]


def prompt(season, pose) -> str:
    _, name, costume, held = season
    _, desc, hand, _ = pose
    hold = f" {held[:-1]}, {hand}." if hand else " His hands stay exactly as in the reference and hold nothing new."
    return f"{LOCK}\n\nPose (must match the reference exactly): Baku is {desc}.\n\nCostume for {name}: {costume}{hold}"


def main() -> None:
    out: list[str] = []
    w = out.append
    w("# Seasonal Baku: image prompts")
    w("")
    w("Prompts for re-rendering Baku in each season's costume (spec 037, User Story 3). The costumes match the")
    w("Gemini renders already in the app (December 2026), so new poses look the same. Each prompt edits one of")
    w("his everyday poses, so the costumed image keeps his exact look, pose and framing. After generating, run")
    w("`import_renders.py` (see the end of this file) to frame the images the way the app expects them.")
    w("")
    w("> Generated by `make_prompts.py`. Change the blocks there and re-run it, rather than editing this file.")
    w("")
    w("## How to generate")
    w("")
    w("1. Use an image tool that can **edit an image or take a character reference image**. A plain text-to-image")
    w("   prompt won't keep Baku's look.")
    w("2. Attach the **reference image** named with each prompt, from")
    w("   `src/DigiByte.Web/wwwroot/images/mascot/poses/`. They're small (about 256 × 288), so upscale them to at")
    w("   least 1024 px high first if your tool needs bigger input.")
    w("3. Paste the prompt. If the tool has a negative prompt field, paste the negative prompt there too.")
    w("4. Ask for a **transparent background**. If your tool can't make one, ask for a plain, flat light-grey")
    w("   background instead: the import script removes a flat background.")
    w("5. Generate a few and keep the one where Baku looks most like the reference.")
    w("6. Save it as `tools/seasonal-art/renders/{season}-{pose}.png`, for example `winter-greeting.png`.")
    w("")
    w("### Check before keeping a render")
    w("")
    w("- His face, eye shape and colors match the reference, and the \"D\" logo is still on his chest.")
    w("- The pose and hands are the same, so he doesn't jump when the season switches on.")
    w("- The hat sits on his head and his eyes are fully visible.")
    w("- The costume is lit and shaded like he is, with no flat or sticker look.")
    w("- Nothing but Baku and his costume is in the image.")
    w("")
    w("## Which images are needed")
    w("")
    w("| | Poses | Count |")
    w("|---|---|---|")
    w("| **Required** | greeting, idea, celebrating (his most-seen poses) | 6 seasons × 3 = 18 |")
    w("| Optional | welcome, thinking, approve, open-arms, no-funds, support | 6 seasons × 6 = 36 |")
    w("")
    w("A pose without a costumed render shows his everyday look, so a season can ship with only its three")
    w("required images. Winter is needed first (Drop 1, by about 12 December), then New Year and the birthday")
    w("(Drop 2, by about 22 December), then the rest in January. The guard poses (guard, protective, locked,")
    w("error) are never costumed.")
    w("")
    w("## Building blocks")
    w("")
    w("### Style lock (starts every prompt)")
    w("")
    w("```text")
    w(LOCK)
    w("```")
    w("")
    w("### Negative prompt")
    w("")
    w("```text")
    w(NEGATIVE)
    w("```")
    w("")
    w("### Costumes")
    w("")
    w("| Season | Costume | Held item (only in poses with a free hand) |")
    w("|---|---|---|")
    for sid, name, costume, held in SEASONS:
        w(f"| **{sid}**, {name} | {costume} | {held} |")
    w("")
    w("### Poses")
    w("")
    w("| Pose | Reference image | Everyday pose | Free hand for the held item |")
    w("|---|---|---|---|")
    for pid, desc, hand, req in POSES:
        w(f"| {pid}{'' if req else ' (optional)'} | `mascot/poses/{pid}.webp` | {desc} | "
          f"{hand or 'none: hands stay exactly as they are'} |")
    w("")
    w("## Copy-ready prompts")
    w("")
    for s in SEASONS:
        w(f"### {s[0]}: {s[1]}")
        w("")
        for p in POSES:
            w(f"#### `{s[0]}-{p[0]}.png` ({'required' if p[3] else 'optional'}), reference `mascot/poses/{p[0]}.webp`")
            w("")
            w("```text")
            w(prompt(s, p))
            w("```")
            w("")
    w("## Importing the renders")
    w("")
    w("```powershell")
    w("python tools/seasonal-art/import_renders.py")
    w("```")
    w("")
    w("For each `renders/{season}-{pose}.png`, the script:")
    w("")
    w("1. removes a flat background if the image has no transparency of its own,")
    w("2. scales Baku so his width, wingtip to wingtip, matches the everyday pose, and lines his feet up with it,")
    w("3. puts him on the everyday pose's canvas with 20 % extra empty room on top, so hats are never cut off,")
    w("4. saves `src/DigiByte.Web/wwwroot/images/seasons/{season}/baku-{pose}.webp` and checks it's at most 60 KB,")
    w("5. writes `renders/preview.png`, each render beside its everyday pose, so you can check nothing jumps.")
    w("")
    w("If a held item sticks out past his wings and throws the scale off, set the scale yourself, for example")
    w("`--scale winter-welcome=0.27`. The script prints the scale it used for every image.")
    with open(os.path.join(HERE, "PROMPTS.md"), "w", encoding="utf-8", newline="\n") as f:
        f.write("\n".join(out) + "\n")


if __name__ == "__main__":
    main()
