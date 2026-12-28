"""Draws the DiskScope app icon into src/DiskScope/Assets/app.ico (16-256 px, PNG frames).

The icon is the pie glyph of the header (Icon.Scope in App.axaml) in white on the accent color.
Small sizes get a thicker stroke and less margin so that the glyph stays readable.
Needs Python 3 with Pillow. Run from anywhere:  python3 build/icon/make-ico.py
"""
import io
import math
import pathlib
import struct

from PIL import Image, ImageDraw

TARGET = pathlib.Path(__file__).resolve().parents[2] / "src/DiskScope/Assets/app.ico"

TOP, BOTTOM = (0x1A, 0x7F, 0xD4), (0x0F, 0x6C, 0xBD)  # accent #0F6CBD with a light top


def arc(cx, cy, r, start, end, steps=48):
    """Points on a circle; the angles are in degrees, clockwise from the right."""
    angles = (math.radians(start + (end - start) * i / steps) for i in range(steps + 1))
    return [(cx + r * math.cos(a), cy + r * math.sin(a)) for a in angles]


# Icon.Scope: three quarters of a pie, and the last quarter moved out
PATHS = [
    [(12, 12), *arc(12, 12, 8.5, 0, 270), (12, 12)],
    [(15.5, 8.5), *arc(15.5, 8.5, 4.7, -90, 0), (15.5, 8.5)],
]
# size -> (stroke width in the 24 grid, margin as share of the size, share of the icon the 24×24 glyph grid takes)
SIZES = {16: (2.6, 0.0, 0.84), 24: (2.4, 0.0, 0.8), 32: (2.2, 1 / 64, 0.74), 48: (2.0, 1 / 40, 0.7),
         64: (1.9, 1 / 32, 0.675), 128: (1.8, 1 / 32, 0.675), 256: (1.8, 1 / 32, 0.675)}
SUPERSAMPLE = 8


def draw(size, stroke, margin, glyph):
    s = size * SUPERSAMPLE
    image = Image.new("RGBA", (s, s), (0, 0, 0, 0))

    # Rounded square with a vertical gradient
    inset = round(s * margin)
    gradient = Image.new("RGBA", (s, s))
    pixels = gradient.load()
    for y in range(s):
        t = y / (s - 1)
        color = tuple(round(a + (b - a) * t) for a, b in zip(TOP, BOTTOM)) + (255,)
        for x in range(s):
            pixels[x, y] = color
    mask = Image.new("L", (s, s), 0)
    ImageDraw.Draw(mask).rounded_rectangle((inset, inset, s - 1 - inset, s - 1 - inset),
                                           radius=round((s - 2 * inset) * 0.23), fill=255)
    image.paste(gradient, (0, 0), mask)

    # Glyph with round caps and joins
    unit = s * glyph / 24
    origin = s / 2 - 12 * unit
    width = stroke * unit
    pen = ImageDraw.Draw(image)
    for path in PATHS:
        points = [(origin + x * unit, origin + y * unit) for x, y in path]
        pen.line(points, fill="white", width=round(width))
        for x, y in points:
            r = width / 2
            pen.ellipse((x - r, y - r, x + r, y + r), fill="white")

    return image.resize((size, size), Image.LANCZOS)


def main():
    frames = []
    for size, (stroke, margin, glyph) in SIZES.items():
        out = io.BytesIO()
        draw(size, stroke, margin, glyph).save(out, "PNG", optimize=True)
        frames.append((size, out.getvalue()))

    entries, data = b"", b""
    offset = 6 + 16 * len(frames)
    for size, png in frames:
        dim = 0 if size >= 256 else size  # 0 means 256 in an ICO directory
        entries += struct.pack("<BBBBHHII", dim, dim, 0, 0, 1, 32, len(png), offset + len(data))
        data += png
    TARGET.parent.mkdir(parents=True, exist_ok=True)
    TARGET.write_bytes(struct.pack("<HHH", 0, 1, len(frames)) + entries + data)
    print(f"{TARGET.name}: {', '.join(str(size) for size, _ in frames)} px, {TARGET.stat().st_size:,} bytes")


if __name__ == "__main__":
    main()
