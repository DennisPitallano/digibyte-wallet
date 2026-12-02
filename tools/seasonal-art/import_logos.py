"""Frames the costumed DigiByte logos for the app (spec 037, contracts/seasonal-assets.md).

Put the generated logos in tools/seasonal-art/renders/ named {season}-logo.png (or .jpg / .webp), on a green screen,
or {season}-{year}-logo.png for a logo that shows a year (New Year's "2027" scarf), which is then used only that year,
then run:

    python tools/seasonal-art/import_logos.py

For each logo it keys out the green screen that touches the edge (green inside the costume, such as holly, stays),
finds the logo's blue ring, and crops a square centred on it that reaches FRAME ring radii each way, so hats and scarves
fit. The ring then fills the middle 1/FRAME of the image, which is how DigiLogo lines it up with the everyday logo.
It saves images/seasons/{season}/logo.webp (or logo-{year}.webp) and writes renders/logo-preview.png with the ring found on each.
"""
from __future__ import annotations

import os
import re
import sys

import numpy as np
from PIL import Image, ImageDraw
from scipy import ndimage

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, "..", ".."))
OUT = os.path.join(ROOT, "src", "DigiByte.Web", "wwwroot", "images", "seasons")
RENDERS = os.path.join(HERE, "renders")

FRAME = 1.5   # the image spans 1.5 ring radii each side of the centre; must match DigiLogo.razor
SIZE = 288    # output pixels: 2x the largest costumed logo (Welcome, 80 px ring -> 120 px image) with room to spare
MAX_BYTES = 60 * 1024
NAME = re.compile(r"^(?P<season>[a-z]+)(-(?P<year>\d{4}))?-logo\.(png|webp|jpe?g)$")


def key_outside_green(px: np.ndarray) -> np.ndarray:
    """Alpha in 0..1. Green that rises above red and blue is background only where it connects to the image edge."""
    r, g, b = px[..., 0], px[..., 1], px[..., 2]
    excess = g - np.maximum(r, b)
    t = np.clip((excess - 28.0) / 52.0, 0.0, 1.0)
    soft = 1.0 - t * t * (3 - 2 * t)
    labels, _ = ndimage.label(excess > 40)
    edge = np.unique(np.concatenate([labels[0], labels[-1], labels[:, 0], labels[:, -1]]))
    outside = np.isin(labels, edge[edge > 0])
    near = ndimage.binary_dilation(outside, iterations=3)
    alpha = np.where(near, soft, 1.0)
    return np.where(alpha < 0.04, 0.0, alpha)


def find_ring(px: np.ndarray, alpha: np.ndarray) -> tuple[float, float, float]:
    """Centre and outer radius of the logo's blue ring, fitted to the left half of its outer edge (hats sit top right
    and scarves along the bottom)."""
    r, g, b = px[..., 0], px[..., 1], px[..., 2]
    blue = (b > 150) & (r < 110) & (g > 60) & (g < 190) & (b - r > 90) & (alpha > 0.5)
    blue = ndimage.binary_opening(blue, iterations=2)
    h, w = blue.shape
    pts = []
    for y in range(0, h, 2):
        xs = np.flatnonzero(blue[y])
        if xs.size and xs[0] < w * 0.5:
            pts.append((xs[0], y))
    pts = np.array(pts, dtype=float)
    cx, cy, rad = 0.0, 0.0, 0.0
    for _ in range(3):  # Kasa fit, then drop points that are off the circle (a scarf, a horn) and fit again
        A = np.column_stack([pts[:, 0], pts[:, 1], np.ones(len(pts))])
        rhs = -(pts[:, 0] ** 2 + pts[:, 1] ** 2)
        a, bb, c = np.linalg.lstsq(A, rhs, rcond=None)[0]
        cx, cy = -a / 2, -bb / 2
        rad = float(np.sqrt(cx * cx + cy * cy - c))
        d = np.abs(np.hypot(pts[:, 0] - cx, pts[:, 1] - cy) - rad)
        pts = pts[d < max(4.0, np.percentile(d, 80))]
    return cx, cy, rad


def save_small(img: Image.Image, path: str) -> int:
    for quality in (90, 84, 78, 70, 62):
        img.save(path, "WEBP", quality=quality, method=6)
        if os.path.getsize(path) <= MAX_BYTES:
            break
    return os.path.getsize(path)


def main() -> int:
    files = sorted(f for f in os.listdir(RENDERS) if NAME.match(f))
    if not files:
        print("No {season}-logo images in", RENDERS)
        return 1
    tiles = []
    for name in files:
        m = NAME.match(name)
        season, year = m["season"], m["year"]
        out_name = f"logo-{year}.webp" if year else "logo.webp"
        src = Image.open(os.path.join(RENDERS, name)).convert("RGB")
        px = np.asarray(src).astype(np.float64)
        alpha = key_outside_green(px)
        out = px.copy()
        out[..., 1] = np.where(alpha < 1.0, np.minimum(px[..., 1], np.maximum(px[..., 0], px[..., 2]) + 6.0), px[..., 1])
        rgba = Image.fromarray(np.dstack([out, alpha * 255.0]).round().clip(0, 255).astype(np.uint8), "RGBA")
        cx, cy, rad = find_ring(px, alpha)
        half = rad * FRAME
        box = (round(cx - half), round(cy - half), round(cx + half), round(cy + half))
        framed = Image.new("RGBA", (box[2] - box[0], box[3] - box[1]), (0, 0, 0, 0))
        framed.paste(rgba.crop((max(box[0], 0), max(box[1], 0), min(box[2], src.width), min(box[3], src.height))),
                     (max(-box[0], 0), max(-box[1], 0)))
        lost = alpha.sum() - np.asarray(framed.getchannel("A")).astype(float).sum() / 255.0
        framed = framed.resize((SIZE, SIZE), Image.LANCZOS)
        os.makedirs(os.path.join(OUT, season), exist_ok=True)
        size = save_small(framed, os.path.join(OUT, season, out_name))
        print(f"{season + ('-' + year if year else ''):15} ring centre ({cx:.0f},{cy:.0f}) r={rad:.0f}  cut off {lost:.0f} px  {size // 1024} KB")
        tile = Image.new("RGBA", (SIZE, SIZE), (20, 28, 60, 255))
        tile.alpha_composite(framed)
        d = ImageDraw.Draw(tile)
        c, rr = SIZE / 2, SIZE / 2 / FRAME
        d.ellipse((c - rr, c - rr, c + rr, c + rr), outline=(255, 0, 255), width=1)
        tiles.append(tile)
    sheet = Image.new("RGBA", (SIZE * len(tiles), SIZE))
    for i, t in enumerate(tiles):
        sheet.paste(t, (i * SIZE, 0))
    sheet.save(os.path.join(RENDERS, "logo-preview.png"))
    return 0


if __name__ == "__main__":
    sys.exit(main())
