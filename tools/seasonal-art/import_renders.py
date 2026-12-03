"""Frames costumed Baku renders for the app (spec 037, contracts/seasonal-assets.md).

Put the generated images in tools/seasonal-art/renders/ named {season}-{pose}.png (or .webp / .jpg), then run:

    python tools/seasonal-art/import_renders.py [--scale winter-welcome=0.27 ...] [--only winter]

For each render it removes the background (a green screen, or any flat colour, when the image has no
transparency of its own), scales Baku so his
width matches the everyday pose, lines his feet up with it, places him on the everyday canvas plus TOP_ROOM of empty
space on top (so hats aren't cut off), and saves images/seasons/{season}/baku-{pose}.webp. It also writes
renders/preview.png with each render beside its everyday pose.
"""
from __future__ import annotations

import argparse
import os
import re
import sys

import numpy as np
from PIL import Image, ImageDraw, ImageFilter
from scipy import ndimage

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, "..", ".."))
POSES = os.path.join(ROOT, "src", "DigiByte.Web", "wwwroot", "images", "mascot", "poses")
OUT = os.path.join(ROOT, "src", "DigiByte.Web", "wwwroot", "images", "seasons")
RENDERS = os.path.join(HERE, "renders")

SEASONS = {"winter", "newyear", "birthday", "lunar", "valentine", "easter", "halloween", "diwali", "thanksgiving"}
COSTUMED_POSES = {"greeting", "idea", "celebrating", "welcome", "thinking", "approve", "open-arms", "no-funds", "support"}
TOP_ROOM = 0.20  # empty room above the everyday canvas, as a share of its height (contracts/baku-image.md)
MAX_BYTES = 60 * 1024
NAME = re.compile(r"^(?P<season>[a-z]+)-(?P<pose>[a-z-]+)\.(png|webp|jpe?g)$")


def remove_background(img: Image.Image, tolerance: int = 38) -> Image.Image:
    """Makes the background transparent: a green screen is keyed out, any other flat colour is flooded from the
    corners. An image with its own transparency is left as it is."""
    rgba = img.convert("RGBA")
    if np.asarray(rgba.getchannel("A")).min() < 250:
        return rgba
    px = np.asarray(rgba.convert("RGB")).astype(np.float64)
    corners = np.array([px[2, 2], px[2, -3], px[-3, 2], px[-3, -3]])
    if np.all(corners[:, 1] - np.maximum(corners[:, 0], corners[:, 2]) > 60):
        return key_green(px)
    rgb = rgba.convert("RGB")
    marker = (255, 0, 255)
    work = rgb.copy()
    w, h = work.size
    for corner in [(0, 0), (w - 1, 0), (0, h - 1), (w - 1, h - 1)]:
        if work.getpixel(corner) != marker:
            ImageDraw.floodfill(work, corner, marker, thresh=tolerance)
    background = np.all(np.asarray(work) == marker, axis=-1)
    alpha = Image.fromarray(np.where(background, 0, 255).astype(np.uint8), "L")
    alpha = alpha.filter(ImageFilter.MinFilter(3)).filter(ImageFilter.GaussianBlur(1.2))  # soften the cut edge
    rgba.putalpha(alpha)
    return rgba


def key_green(px: np.ndarray, soft: tuple[float, float] = (28.0, 80.0)) -> Image.Image:
    """Chroma-keys a green screen. Baku is navy, blue and cyan, so green that rises above both red and blue is
    background. Green spill on the edges is pulled back to the larger of red and blue."""
    r, g, b = px[..., 0], px[..., 1], px[..., 2]
    excess = g - np.maximum(r, b)
    t = np.clip((excess - soft[0]) / (soft[1] - soft[0]), 0.0, 1.0)
    alpha = 1.0 - t * t * (3 - 2 * t)
    alpha = np.where(alpha < 0.04, 0.0, alpha)
    out = px.copy()
    out[..., 1] = np.minimum(g, np.maximum(r, b) + 6.0)  # despill
    rgba = np.dstack([out, alpha * 255.0]).round().clip(0, 255).astype(np.uint8)
    return Image.fromarray(rgba, "RGBA")


def main_body_box(img: Image.Image) -> tuple[int, int, int, int]:
    """The bounding box of the largest solid shape: Baku with his wings, costume and anything he holds, without
    loose confetti or sparkles around him."""
    solid = np.asarray(img.getchannel("A")) > 128
    labels, count = ndimage.label(solid)
    if count == 0:
        raise ValueError("the image is empty after removing the background")
    sizes = ndimage.sum(solid, labels, range(1, count + 1))
    ys, xs = np.nonzero(labels == int(np.argmax(sizes)) + 1)
    return xs.min(), ys.min(), xs.max() + 1, ys.max() + 1


def fit_loose_parts(wide: np.ndarray, region: tuple[int, int, int, int]) -> np.ndarray:
    """Keeps loose parts (props, confetti) inside the canvas `region` of a larger working image: Baku himself is
    untouched, a big loose prop that would be cut (the idea bulb) slides inward until it fits, and small confetti
    that would be cut is dropped."""
    x0, y0, x1, y1 = region
    alpha = wide[..., 3]
    # Solid parts only, with thin bridges (sparkle trails, glow) broken, so a prop near Baku counts as its own part.
    strong = ndimage.binary_opening(alpha > 160, iterations=2)
    labels, count = ndimage.label(strong, structure=np.ones((3, 3)))
    if count <= 1:
        return wide
    areas = ndimage.sum(strong, labels, range(1, count + 1))
    # every faint pixel (glow, soft edges, bridges) belongs to the nearest solid part
    _, (iy, ix) = ndimage.distance_transform_edt(labels == 0, return_indices=True)
    labels = np.where(alpha > 0, labels[iy, ix], 0)
    main = int(np.argmax(areas)) + 1
    out = wide.copy()
    for i, box in enumerate(ndimage.find_objects(labels, max_label=count), start=1):
        if i == main or box is None:
            continue
        ys, xs = box
        if xs.start >= x0 and xs.stop <= x1 and ys.start >= y0 and ys.stop <= y1:
            continue  # already inside
        part = (labels == i) & (alpha > 0)
        out[part, 3] = 0
        w, h = xs.stop - xs.start, ys.stop - ys.start
        if areas[i - 1] < 0.01 * areas[main - 1] or w > (x1 - x0) * 0.5 or h > (y1 - y0) * 0.5:
            continue  # small confetti, or too big to move: drop it
        dx = (x0 + 2 - xs.start) if xs.start < x0 else (x1 - 2 - xs.stop) if xs.stop > x1 else 0
        dy = (y0 + 2 - ys.start) if ys.start < y0 else (y1 - 2 - ys.stop) if ys.stop > y1 else 0
        py, px = np.nonzero(part)
        src = wide[py, px]
        dst = out[py + dy, px + dx]
        a_src = src[:, 3:4] / 255.0
        dst[:, :3] = src[:, :3] * a_src + dst[:, :3] * (1 - a_src)
        dst[:, 3] = np.maximum(dst[:, 3], src[:, 3])
        out[py + dy, px + dx] = dst
    return out


def width_scale(render: Image.Image, everyday: Image.Image) -> float:
    """The scale that makes Baku's outline as wide as in the everyday pose."""
    ref_box = everyday.getchannel("A").point(lambda v: 255 if v > 24 else 0).getbbox()
    bx0, _, bx1, _ = main_body_box(render)
    return (ref_box[2] - ref_box[0]) / (bx1 - bx0)


def frame(render: Image.Image, everyday: Image.Image, scale: float | None) -> tuple[Image.Image, float]:
    """Scales and places the render so Baku matches the everyday pose, on the canvas plus TOP_ROOM."""
    ref_box = everyday.getchannel("A").point(lambda v: 255 if v > 24 else 0).getbbox()
    ref_w = ref_box[2] - ref_box[0]
    bx0, by0, bx1, by1 = main_body_box(render)
    if scale is None:
        scale = ref_w / (bx1 - bx0)
    big = render.resize((max(1, round(render.width * scale)), max(1, round(render.height * scale))), Image.LANCZOS)

    room = round(everyday.height * TOP_ROOM)
    cw, ch = everyday.width, everyday.height + room
    margin = cw  # work on a larger image so parts past the edge can still be moved back in
    wide = Image.new("RGBA", (cw + 2 * margin, ch + 2 * margin), (0, 0, 0, 0))
    # line Baku's centre up with the everyday centre, and his feet with the everyday feet
    x = margin + round((ref_box[0] + ref_box[2]) / 2 - (bx0 + bx1) / 2 * scale)
    y = margin + round(room + ref_box[3] - by1 * scale)
    big = big.crop((max(0, -x), max(0, -y), big.width, big.height))
    wide.alpha_composite(big.crop((0, 0, min(big.width, wide.width - max(0, x)), min(big.height, wide.height - max(0, y)))),
                         (max(0, x), max(0, y)))
    fitted = fit_loose_parts(np.asarray(wide).copy(), (margin, margin, margin + cw, margin + ch))
    return Image.fromarray(fitted, "RGBA").crop((margin, margin, margin + cw, margin + ch)), scale


def save_webp(img: Image.Image, path: str) -> int:
    for quality in (88, 84, 80, 76, 72):
        img.save(path, "WEBP", quality=quality, method=6)
        size = os.path.getsize(path)
        if size <= MAX_BYTES:
            return size
    return size


def main() -> int:
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--scale", action="append", default=[], metavar="SEASON-POSE=FACTOR",
                    help="set the scale for one render instead of matching widths")
    ap.add_argument("--only", help="import only this season")
    ap.add_argument("--per-image", action="store_true",
                    help="match each render's width on its own instead of one shared scale per pose")
    ap.add_argument("--out", default=OUT, help="where the seasons folders are (default: the app's images/seasons)")
    ap.add_argument("--renders", default=RENDERS, help="folder of renders (default: tools/seasonal-art/renders)")
    args = ap.parse_args()
    overrides = {k: float(v) for k, v in (s.split("=", 1) for s in args.scale)}

    if not os.path.isdir(args.renders):
        print(f"No renders folder at {args.renders}. See PROMPTS.md.")
        return 1

    # First pass: load and key every render, and measure the width-matching scale of each.
    loaded: dict[str, tuple[Image.Image, Image.Image]] = {}
    width_scales: dict[str, list[float]] = {}
    for name in sorted(os.listdir(args.renders)):
        m = NAME.match(name)
        if not m or m["season"] not in SEASONS or m["pose"] not in COSTUMED_POSES:
            continue
        if args.only and m["season"] != args.only:
            continue
        everyday = Image.open(os.path.join(POSES, f"{m['pose']}.webp")).convert("RGBA")
        render = remove_background(Image.open(os.path.join(args.renders, name)))
        loaded[f"{m['season']}-{m['pose']}"] = (everyday, render)
        width_scales.setdefault(m["pose"], []).append(width_scale(render, everyday))
    # One scale per pose: the image tool draws Baku at the same size in every render, but his wings spread
    # differently and props (the idea bulb) can join his outline, so a single width is a poor ruler. The median
    # across seasons keeps him the same size whichever season is on.
    shared = {pose: float(np.median(v)) for pose, v in width_scales.items()} if not args.per_image else {}

    done: list[tuple[str, Image.Image, Image.Image]] = []
    problems = 0
    for name in sorted(os.listdir(args.renders)):
        m = NAME.match(name)
        if not m or name.startswith(("preview", "logo-preview")) or "-logo." in name:
            continue
        season, pose = m["season"], m["pose"]
        if season not in SEASONS or pose not in COSTUMED_POSES:
            print(f"skip {name}: expected {{season}}-{{pose}} with a season in {sorted(SEASONS)} "
                  f"and a pose in {sorted(COSTUMED_POSES)}")
            problems += 1
            continue
        if args.only and season != args.only:
            continue
        everyday, render = loaded[f"{season}-{pose}"]
        framed, scale = frame(render, everyday, overrides.get(f"{season}-{pose}", shared.get(pose)))
        os.makedirs(os.path.join(args.out, season), exist_ok=True)
        out = os.path.join(args.out, season, f"baku-{pose}.webp")
        size = save_webp(framed, out)
        clipped = framed.getchannel("A").crop((0, 0, framed.width, 1)).getextrema()[1] > 24
        flags = []
        if size > MAX_BYTES:
            flags.append(f"over {MAX_BYTES // 1024} KB")
        if clipped:
            flags.append("touches the top edge: something may be cut off")
        problems += bool(flags)
        print(f"{season}-{pose}: scale {scale:.3f}, {size / 1024:.1f} KB{'  ! ' + '; '.join(flags) if flags else ''}")
        done.append((f"{season}-{pose}", everyday, framed))

    if done:
        write_preview(done, os.path.join(args.renders, "preview.png"))
        print(f"preview: {os.path.join(args.renders, 'preview.png')}")
    else:
        print("No renders found. Name them {season}-{pose}.png, for example winter-greeting.png.")
    return 1 if problems else 0


def write_preview(done, path: str) -> None:
    """Each render beside its everyday pose, on the same canvas, with the everyday outline over the render."""
    cell_w, cell_h = 220, 300
    sheet = Image.new("RGB", (cell_w * 2 + 20, cell_h * len(done)), (236, 239, 246))
    for row, (_, everyday, framed) in enumerate(done):
        room = framed.height - everyday.height
        padded = Image.new("RGBA", framed.size, (0, 0, 0, 0))
        padded.alpha_composite(everyday, (0, room))
        outline = padded.getchannel("A").point(lambda v: 255 if v > 24 else 0).filter(ImageFilter.FIND_EDGES)
        overlay = framed.copy()
        overlay.paste(Image.new("RGBA", framed.size, (255, 60, 120, 200)), (0, 0), outline)
        for col, img in enumerate((padded, overlay)):
            scaled = img.resize((cell_w, round(cell_w * img.height / img.width)), Image.LANCZOS)
            sheet.paste(scaled, (col * (cell_w + 20), row * cell_h), scaled)
    sheet.save(path)


if __name__ == "__main__":
    sys.exit(main())
