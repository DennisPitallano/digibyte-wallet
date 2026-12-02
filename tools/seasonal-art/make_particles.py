"""Backdrop particle sprites for spec 037 (seasonal & holiday themes): the small shapes that drift across a season's
background. Writes images/seasons/{season}/particle.webp for winter (snowflake), valentine (heart) and halloween (bat).

Baku's costumed poses are not made here: they are re-rendered with an image model (PROMPTS.md) and framed by
import_renders.py.

Run from the repository root:  python tools/seasonal-art/make_particles.py
Needs Pillow with WebP support.
"""
from __future__ import annotations

import math
import os

from PIL import Image, ImageDraw

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
OUT = os.path.join(ROOT, "src", "DigiByte.Web", "wwwroot", "images", "seasons")
SS = 4  # supersampling factor for smooth edges


def canvas(w: int, h: int) -> tuple[Image.Image, ImageDraw.ImageDraw]:
    img = Image.new("RGBA", (w * SS, h * SS), (0, 0, 0, 0))
    return img, ImageDraw.Draw(img)


def finish(img: Image.Image, w: int, h: int) -> Image.Image:
    return img.resize((w, h), Image.LANCZOS)


def snowflake() -> Image.Image:
    w = h = 64
    img, d = canvas(w, h)
    c = 32 * SS
    for k in range(6):
        a = k * math.pi / 3
        x, y = c + math.cos(a) * 28 * SS, c + math.sin(a) * 28 * SS
        d.line([(c, c), (x, y)], fill=(255, 255, 255, 255), width=4 * SS)
        for t in (0.45, 0.7):
            bx, by = c + math.cos(a) * 28 * SS * t, c + math.sin(a) * 28 * SS * t
            for s in (-1, 1):
                b = a + s * math.pi / 4
                d.line([(bx, by), (bx + math.cos(b) * 8 * SS, by + math.sin(b) * 8 * SS)],
                       fill=(255, 255, 255, 255), width=3 * SS)
    return finish(img, w, h)


def heart() -> Image.Image:
    w, h = 40, 36
    img, d = canvas(w, h)
    S = SS
    fill = (232, 44, 92, 255)
    d.ellipse([2 * S, 2 * S, 22 * S, 22 * S], fill=fill)
    d.ellipse([18 * S, 2 * S, 38 * S, 22 * S], fill=fill)
    d.polygon([(3 * S, 15 * S), (37 * S, 15 * S), (20 * S, 34 * S)], fill=fill)
    d.ellipse([8 * S, 6 * S, 15 * S, 11 * S], fill=(255, 178, 200, 255))  # a soft highlight
    return finish(img, w, h)


def bat() -> Image.Image:
    w, h = 64, 36
    img, d = canvas(w, h)
    S = SS
    col = (40, 26, 60, 255)
    d.polygon([(32 * S, 12 * S), (4 * S, 4 * S), (10 * S, 18 * S), (2 * S, 26 * S), (20 * S, 24 * S), (32 * S, 32 * S),
               (44 * S, 24 * S), (62 * S, 26 * S), (54 * S, 18 * S), (60 * S, 4 * S)], fill=col)
    d.ellipse([26 * S, 8 * S, 38 * S, 22 * S], fill=col)
    return finish(img, w, h)


PARTICLES = {"winter": snowflake, "valentine": heart, "halloween": bat}


def main() -> None:
    for season, draw in PARTICLES.items():
        folder = os.path.join(OUT, season)
        os.makedirs(folder, exist_ok=True)
        path = os.path.join(folder, "particle.webp")
        draw().save(path, "WEBP", quality=90, method=6)
        print(f"{season:10s} {os.path.getsize(path) / 1024:5.1f} KB")


if __name__ == "__main__":
    main()
