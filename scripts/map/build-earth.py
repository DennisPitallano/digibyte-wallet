"""Builds the two pictures of Earth behind the merchant map's globe (docs/MERCHANT_MAP.md, "Map data"). Needs Pillow and numpy.

    python scripts/map/build-earth.py <folder with day.jpg and night.jpg>

The sources are NASA's, free to use: Blue Marble Next Generation (day) and Black Marble 2016 (night); scripts/map/README.md has the
addresses. The clouds aren't a photo: they are made here, always the same ones.
"""
import site
import sys
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path

sys.path.append(site.getusersitepackages())  # also found with "python -I"
import numpy as np
from PIL import Image

WIDTH, HEIGHT = 2560, 1280
OUT = Path(__file__).resolve().parents[2] / 'src/DigiByte.Pay.Web/wwwroot/data/map'


def noise(x, y, z, seed):
    """Smooth random values between 0 and 1 in space, so that they meet at the date line and the poles."""
    lattice = np.random.default_rng(seed).random((32, 32, 32), dtype=np.float32)
    cells = [np.floor(v).astype(np.int32) for v in (x, y, z)]
    parts = [(v - c) for v, c in zip((x, y, z), cells)]
    parts = [p * p * (3 - 2 * p) for p in parts]
    total = 0
    for corner in range(8):
        weight, at = 1, []
        for axis in range(3):
            high = corner >> axis & 1
            weight = weight * (parts[axis] if high else 1 - parts[axis])
            at.append((cells[axis] + high) & 31)
        total = total + weight * lattice[at[0], at[1], at[2]]
    return total


def layers(x, y, z, seed, octaves):
    sizes = [0.55 ** i for i in range(octaves)]
    with ThreadPoolExecutor(4) as pool:
        parts = pool.map(lambda i: sizes[i] * noise(x * 2 ** i, y * 2 ** i, z * 2 ** i, seed + i), range(octaves))
        return sum(parts) / sum(sizes)


def clouds():
    lon = np.linspace(-np.pi, np.pi, WIDTH, endpoint=False, dtype=np.float32)[None, :]
    lat = np.linspace(np.pi / 2, -np.pi / 2, HEIGHT, dtype=np.float32)[:, None]
    x, y, z = np.cos(lat) * np.cos(lon), np.cos(lat) * np.sin(lon), np.sin(lat) * np.ones_like(lon)
    # Pushed around by other noise, which gives curls and streaks; flatter from north to south, like weather.
    push = [layers(x * 2 + 9, y * 2, z * 3, seed, 4) - 0.5 for seed in (11, 22, 33)]
    fine = layers(x * 4 + 3 * push[0], y * 4 + 3 * push[1], z * 8 + 3 * push[2], 44, 7)
    wide = layers(x * 1.6 + push[1], y * 1.6 + push[2], z * 2.4 + push[0], 77, 3)
    degrees = np.degrees(lat)
    # More near the equator and in the temperate zones, few over the deserts between them.
    belts = 0.5 + 0.35 * np.exp(-(degrees / 9) ** 2) + 0.5 * np.exp(-((np.abs(degrees) - 52) / 16) ** 2)
    amount = fine * 0.65 + wide * 0.35 + (belts - 0.75) * 0.16
    cover = np.clip((amount - 0.535) / 0.15, 0, 1)
    return (cover ** 1.3 * 0.6)[..., None]


def picture(path):
    return np.asarray(Image.open(path).convert('RGB').resize((WIDTH, HEIGHT), Image.LANCZOS), dtype=np.float32) / 255


def save(values, name, quality):
    path = OUT / name
    Image.fromarray((np.clip(values, 0, 1) * 255).round().astype(np.uint8)).save(path, 'WEBP', quality=quality, method=6)
    print(f'{path.name}: {path.stat().st_size / 1024:.0f} KB')


source = Path(sys.argv[1])
day = picture(source / 'day.jpg')
day = day ** 0.82 * 1.06  # a little brighter: the original is made for print
grey = day.mean(axis=2, keepdims=True)
day = grey + (day - grey) * 1.15
# Snow and ice in a soft grey-blue: pure white glares, and hides borders, names and groups.
snow = np.clip((day.min(axis=2, keepdims=True) - 0.45) / 0.4, 0, 1)
day = day * (1 - snow) + day * np.array([0.66, 0.72, 0.78]) * snow
cover = clouds()
save(day * (1 - cover) + cover * np.array([0.97, 0.98, 1.0]), 'earth-day.webp', 62)
# Only the lights: the faint land and sea of the original come from the day picture.
night = picture(source / 'night.jpg').max(axis=2)
save(np.clip((night - 0.38) / 0.5, 0, 1), 'earth-night.webp', 50)
