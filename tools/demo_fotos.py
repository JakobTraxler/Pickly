"""Erzeugt künstliche Landschafts-"Fotos" als Sony-ARW-Dateien (nur Vorschau-JPEG, wie sie Pickly liest).

Nur für Tests und Screenshots:  python tools/demo_fotos.py <Zielordner> [Anzahl]
Braucht: numpy, Pillow
"""
import io
import struct
import sys
from pathlib import Path

import numpy as np
from PIL import Image, ImageFilter

# Himmel oben, Himmel am Horizont, ferne Berge, naher Vordergrund, Sonne
PALETTES = [
    ((38, 60, 110), (250, 176, 120), (150, 120, 150), (24, 26, 44), (255, 236, 200)),
    ((90, 150, 210), (222, 236, 244), (138, 168, 190), (34, 62, 48), (255, 255, 245)),
    ((22, 28, 62), (214, 110, 110), (104, 72, 116), (16, 14, 30), (255, 214, 170)),
    ((120, 160, 180), (240, 232, 214), (170, 180, 180), (58, 66, 56), (255, 250, 232)),
    ((10, 16, 40), (44, 74, 110), (36, 54, 84), (8, 12, 22), (236, 240, 250)),
    ((70, 120, 170), (255, 214, 150), (170, 150, 140), (70, 52, 34), (255, 244, 214)),
    ((150, 180, 200), (236, 240, 244), (180, 196, 210), (92, 110, 124), (255, 255, 255)),
    ((40, 90, 100), (190, 222, 200), (92, 140, 136), (14, 44, 44), (250, 255, 235)),
]


def ridge(rng, width, rough):
    """Berglinie aus mehreren Oktaven Rauschen, 0..1."""
    x = np.linspace(0, 1, width)
    y = np.zeros(width)
    amp, freq = 1.0, rng.uniform(1.5, 3.0)
    for _ in range(8):
        n = int(freq) + 3
        y += amp * np.interp(x * freq, np.arange(n), rng.random(n))
        amp *= rough
        freq *= 2.1
    y -= y.min()
    return y / y.max()


def landscape(seed, w, h):
    rng = np.random.default_rng(seed)
    top, hor, far, near, sun = (np.array(c, np.float32) for c in PALETTES[seed % len(PALETTES)])
    yy, xx = np.mgrid[0:h, 0:w].astype(np.float32)
    horizon = h * rng.uniform(0.52, 0.66)
    t = np.clip(yy / horizon, 0, 1)[..., None] ** 1.3
    img = top * (1 - t) + hor * t

    # Sonne mit weichem Schein, Sterne bei Nacht
    sx, sy = w * rng.uniform(0.2, 0.8), horizon * rng.uniform(0.35, 0.85)
    d = np.hypot(xx - sx, yy - sy)
    r = h * rng.uniform(0.02, 0.035)
    img += ((sun - img) * np.exp(-(d / (h * 0.22)) ** 1.1)[..., None]) * 0.65
    img += (sun - img) * np.clip((r - d) / 3 + 0.5, 0, 1)[..., None]
    if top.sum() < 160:
        stars = rng.random((h, w)) > 0.9994
        glow = np.asarray(Image.fromarray((stars * 255).astype(np.uint8)).filter(ImageFilter.GaussianBlur(1.0)), np.float32)
        img += (glow * 4.0 * (1 - t[..., 0]))[..., None]

    # Wolkenbänder
    small = rng.random((9, 14)).astype(np.float32)
    clouds = np.asarray(Image.fromarray(small).resize((w, h), Image.BICUBIC)) * 0.6
    fine = rng.random((40, 30)).astype(np.float32)
    clouds = clouds + np.asarray(Image.fromarray(fine).resize((w, h), Image.BICUBIC)) * 0.4
    img += (hor * 1.05 - img) * (np.clip(clouds - 0.52, 0, 1) * 1.6 * (1 - t[..., 0] * 0.5))[..., None]

    # Bergketten mit Dunst dazwischen
    lake = seed % 3 == 0
    layers = 5
    for i in range(layers):
        f = i / (layers - 1)
        line = horizon - h * (0.26 - 0.20 * f) * ridge(rng, w, 0.46 + 0.06 * f) + h * (0.02 + (0.10 if lake else 0.24) * f)
        if i == layers - 1:  # Wald: feine Baumspitzen
            trees = np.abs(((np.arange(w) * rng.uniform(0.05, 0.08)) % 1) - 0.5) * 2
            line -= h * 0.035 * trees * (0.5 + 0.5 * ridge(rng, w, 0.75))
        mask = np.clip(yy - line, 0, 1)[..., None]
        depth = np.clip((yy - line) / (h * 0.3), 0, 1)[..., None]
        color = far * (1 - f) + near * f
        shade = color * (1 - 0.25 * depth) + (hor - color) * (0.35 * (1 - f) * depth)
        img = img * (1 - mask) + shade * mask

    if lake:  # Spiegelung
        shore = int(horizon + h * 0.13)
        rows = np.clip(2 * shore - np.arange(shore, h) * 1.0 - (np.arange(shore, h) - shore) * 0.35, 0, h - 1).astype(int)
        wave = (np.sin(np.arange(shore, h) * 0.9) * 2 + rng.normal(0, 1.2, h - shore)).astype(int)
        mirror = np.stack([np.roll(img[y], s, axis=0) for y, s in zip(rows, wave)])
        img[shore:] = mirror * 0.72 + hor * 0.08

    img += rng.normal(0, 3.0, (h, w, 1))
    vignette = 1 - 0.28 * (((xx / w - 0.5) ** 2 + (yy / h - 0.5) ** 2) * 2)
    return Image.fromarray(np.clip(img * vignette[..., None], 0, 255).astype(np.uint8))


def ifd(offset, entries, following=0):
    data = struct.pack("<H", len(entries))
    for tag, kind, value in sorted(entries):
        data += struct.pack("<HHIHH", tag, 3, 1, value, 0) if kind == 3 else struct.pack("<HHII", tag, 4, 1, value)
    return data + struct.pack("<I", following)


def arw(photo):
    """TIFF-Aufbau wie bei Sony: IFD0 mit Vorschau, IFD1 mit Thumbnail."""
    orientation = 1
    if photo.height > photo.width:
        photo, orientation = photo.rotate(90, expand=True), 6
    big, small = io.BytesIO(), io.BytesIO()
    photo.save(big, "JPEG", quality=90)
    photo.resize((160, 107)).save(small, "JPEG", quality=80)
    big, small = big.getvalue(), small.getvalue()
    big += b"\0" * (len(big) % 2)
    small += b"\0" * (len(small) % 2)
    at_big, at_small = 8, 8 + len(big)
    at0 = at_small + len(small)
    at1 = at0 + 2 + 3 * 12 + 4
    return (b"II*\0" + struct.pack("<I", at0) + big + small
            + ifd(at0, [(0x0112, 3, orientation), (0x0201, 4, at_big), (0x0202, 4, len(big))], at1)
            + ifd(at1, [(0x0201, 4, at_small), (0x0202, 4, len(small))]))


if __name__ == "__main__":
    target = Path(sys.argv[1])
    target.mkdir(parents=True, exist_ok=True)
    for n in range(int(sys.argv[2]) if len(sys.argv) > 2 else 36):
        size = (1080, 1616) if n % 9 == 6 else (1616, 1080)
        (target / f"DSC0{4210 + n}.ARW").write_bytes(arw(landscape(n, *size)))
