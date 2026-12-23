"""Erzeugt künstliche Landschafts-"Fotos" als Sony-ARW-Dateien (Vorschau, Aufnahmedaten, Serie).

Nur für Tests und Screenshots:  python tools/demo_fotos.py <Zielordner> [Anzahl] [erste Nummer]
Braucht: numpy, Pillow
"""
import io
import struct
import sys
from datetime import datetime, timedelta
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


def tiff(base, blocks):
    """Baut IFDs hintereinander. blocks: Liste von (Name, Einträge, Folge-IFD); Werte dürfen Bytes oder "@Name" sein."""
    sizes, at = {}, base
    for name, entries, _ in blocks:
        sizes[name] = at
        at += 2 + 12 * len(entries) + 4
        at += sum(len(v) + len(v) % 2 for _, _, _, v in entries if isinstance(v, bytes) and len(v) > 4)
    out = b""
    for name, entries, following in blocks:
        extra_at, extra = sizes[name] + 2 + 12 * len(entries) + 4, b""
        data = struct.pack("<H", len(entries))
        for tag, kind, count, value in sorted(entries, key=lambda e: e[0]):
            if isinstance(value, str):
                value = struct.pack("<I", sizes[value[1:]])
            elif isinstance(value, int):
                value = struct.pack("<HH", value, 0) if kind == 3 else struct.pack("<I", value)
            if len(value) > 4:
                pointer = struct.pack("<I", extra_at + len(extra))
                extra += value + b"\0" * (len(value) % 2)
                value = pointer
            data += struct.pack("<HHI", tag, kind, count) + value.ljust(4, b"\0")
        out += data + struct.pack("<I", sizes[following] if following else 0) + extra
    return out


def text(tag, value):
    raw = value.encode() + b"\0"
    return tag, 2, len(raw), raw


def ratio(tag, a, b, kind=5):
    return tag, kind, 1, struct.pack("<II" if kind == 5 else "<ii", a, b)


def sensor(photo):
    """Unkomprimierte 14-Bit-Sensordaten (RGGB) wie bei Sony."""
    linear = (np.asarray(photo, np.float32) / 255) ** 2.2 * 15000
    raw = np.empty(linear.shape[:2], np.float32)
    raw[0::2, 0::2] = linear[0::2, 0::2, 0] / 2.5
    raw[0::2, 1::2] = linear[0::2, 1::2, 1]
    raw[1::2, 0::2] = linear[1::2, 0::2, 1]
    raw[1::2, 1::2] = linear[1::2, 1::2, 2] / 1.5
    return np.clip(raw + 512, 0, 16383).astype("<u2").tobytes()


def arw(photo, taken, settings, full=None):
    """TIFF-Aufbau wie bei Sony: IFD0 mit Vorschau, EXIF, optional Sensordaten, IFD1 mit Thumbnail."""
    orientation = 1
    size = full.size if full else photo.size
    if photo.height > photo.width:
        photo, orientation = photo.rotate(90, expand=True), 6
        size = size[::-1]
    big, small = io.BytesIO(), io.BytesIO()
    photo.save(big, "JPEG", quality=90)
    photo.resize((160, 107)).save(small, "JPEG", quality=80)
    big, small = big.getvalue(), small.getvalue()
    big += b"\0" * (len(big) % 2)
    small += b"\0" * (len(small) % 2)
    raw = sensor(full) if full else b""
    at_big, at_small, at_raw = 8, 8 + len(big), 8 + len(big) + len(small)
    base = at_raw + len(raw)
    shutter, aperture, iso, focal = settings

    ifd0 = [text(0x010F, "SONY"), text(0x0110, "ILCE-DEMO"), (0x0112, 3, 1, orientation),
            (0x0201, 4, 1, at_big), (0x0202, 4, 1, len(big)), (0x8769, 4, 1, "@exif")]
    exif = [ratio(0x829A, 1, shutter), ratio(0x829D, int(aperture * 10), 10), (0x8827, 3, 1, iso),
            text(0x9003, taken.strftime("%Y:%m:%d %H:%M:%S")), ratio(0x9204, -3, 10, 10), ratio(0x920A, focal, 1),
            (0xA002, 4, 1, size[0]), (0xA003, 4, 1, size[1]), text(0xA434, "Demo 24-70mm F2.8")]
    blocks = [("ifd0", ifd0, "ifd1"), ("exif", exif, None), ("ifd1", [(0x0201, 4, 1, at_small), (0x0202, 4, 1, len(small))], None)]
    if full:
        ifd0.append((0x014A, 4, 1, "@raw"))
        w, h = full.size
        blocks.append(("raw", [(0x0100, 3, 1, w), (0x0101, 3, 1, h), (0x0102, 3, 1, 14), (0x0103, 3, 1, 1), (0x0106, 3, 1, 32803),
                               (0x0111, 4, 1, at_raw), (0x0117, 4, 1, len(raw)), (0x828E, 1, 4, b"\0\1\1\2"),
                               (0x7310, 3, 4, struct.pack("<4H", 512, 512, 512, 512)), (0x7313, 8, 4, struct.pack("<4H", 2560, 1024, 1024, 1536)),
                               (0xC61F, 4, 2, struct.pack("<II", 8, 8)), (0xC620, 4, 2, struct.pack("<II", w - 16, h - 16))], None))
    return b"II*\0" + struct.pack("<I", base) + big + small + raw + tiff(base, blocks)


if __name__ == "__main__":
    target = Path(sys.argv[1])
    target.mkdir(parents=True, exist_ok=True)
    count = int(sys.argv[2]) if len(sys.argv) > 2 else 36
    first = int(sys.argv[3]) if len(sys.argv) > 3 else 0
    time = datetime(2026, 9, 12, 17, 40, 0)
    for n in range(first, first + count):
        burst = 14 <= n <= 18  # fünf Bilder im Sekundenabstand = eine Serie
        time += timedelta(seconds=1 if burst and n > 14 else 35 + n * 7 % 50)
        settings = [(250, 2.8, 100, 24), (500, 5.6, 200, 35), (60, 4.0, 1600, 50), (1000, 2.8, 400, 70)][n % 4]
        full = None
        if burst:  # gleiche Szene, leicht versetzter Ausschnitt
            wide = landscape(14, 1700, 1136)
            photo = wide.crop(((n - 14) * 20, (n - 14) * 13, (n - 14) * 20 + 1616, (n - 14) * 13 + 1080))
        elif n == 0:  # mit Sensordaten in höherer Auflösung (für die Lupe)
            full = landscape(n, 4848, 3240)
            photo = full.resize((1616, 1080), Image.LANCZOS)
        else:
            photo = landscape(n, *((1080, 1616) if n % 9 == 6 else (1616, 1080)))
        (target / f"DSC0{4210 + n}.ARW").write_bytes(arw(photo, time, settings, full))
