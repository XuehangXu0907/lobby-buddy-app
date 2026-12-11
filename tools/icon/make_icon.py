"""App icon: the window's logo mark, "LB" in dark ink on a green gradient rounded square, at every size Windows asks for
(16/20/24/32/40/48/64 as BMP, 256 as PNG), so the taskbar, the tray and Explorer at 100-200 % scaling each get a sharp
frame instead of a scaled 16 px one.

Usage: python tools/icon/make_icon.py [output.ico] [--sheet preview.png]
Needs Pillow. Default output: src/LobbyBuddy/app.ico (relative to the repo root).
"""
import io
import struct
import sys
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont

# The window's LogoBrush (#63E2B7 -> #2F9E78, top-left to bottom-right) and LogoInk (#0D2A20), see Theme.xaml.
TOP = (0x63, 0xE2, 0xB7)
BOTTOM = (0x2F, 0x9E, 0x78)
INK = (0x0D, 0x2A, 0x20, 255)
FONT = "C:/Windows/Fonts/seguibl.ttf"   # Segoe UI Black, as WPF draws the logo's ExtraBold
SIZES = [16, 20, 24, 32, 40, 48, 64, 256]


def gradient(big: int) -> Image.Image:
    img = Image.new("RGBA", (big, big))
    px = img.load()
    for y in range(big):
        for x in range(big):
            t = (x + y) / (2 * (big - 1))
            px[x, y] = tuple(round(a + (b - a) * t) for a, b in zip(TOP, BOTTOM)) + (255,)
    return img


def render(size: int) -> Image.Image:
    scale = 8 if size < 128 else 2
    big = size * scale
    mask = Image.new("L", (big, big), 0)
    # Full bleed with a small corner radius, like the window's 18 px mark with CornerRadius 5.
    ImageDraw.Draw(mask).rounded_rectangle([0, 0, big - 1, big - 1], radius=big * 0.24, fill=255)
    img = Image.new("RGBA", (big, big), (0, 0, 0, 0))
    img.paste(gradient(big), (0, 0), mask)
    d = ImageDraw.Draw(img)
    # Small frames get relatively larger letters so they stay readable.
    share = 0.70 if size <= 20 else 0.64 if size <= 32 else 0.60
    font = ImageFont.truetype(FONT, 100)
    box = d.textbbox((0, 0), "LB", font=font)
    font = ImageFont.truetype(FONT, int(100 * big * share / (box[2] - box[0])))
    box = d.textbbox((0, 0), "LB", font=font)
    w, h = box[2] - box[0], box[3] - box[1]
    d.text(((big - w) / 2 - box[0], (big - h) / 2 - box[1]), "LB", font=font, fill=INK)
    return img.resize((size, size), Image.LANCZOS)


def bmp_entry(img: Image.Image) -> bytes:
    size = img.width
    header = struct.pack("<IiiHHIIiiII", 40, size, size * 2, 1, 32, 0, 0, 0, 0, 0, 0)
    pixels = bytearray()
    for y in range(size - 1, -1, -1):  # bottom-up
        for x in range(size):
            r, g, b, a = img.getpixel((x, y))
            pixels += bytes((b, g, r, a))
    row = ((size + 31) // 32) * 4
    mask = bytearray()
    for y in range(size - 1, -1, -1):
        bits = bytearray(row)
        for x in range(size):
            if img.getpixel((x, y))[3] == 0:
                bits[x // 8] |= 0x80 >> (x % 8)
        mask += bits
    return header + bytes(pixels) + bytes(mask)


def png_entry(img: Image.Image) -> bytes:
    buf = io.BytesIO()
    img.save(buf, format="PNG")
    return buf.getvalue()


def sheet(path: str) -> None:
    """Each frame at 1:1 and 4x, on a light and a dark strip, for a visual check."""
    frames = [render(s) for s in SIZES[:-1]]
    width = sum(s * 4 + 24 for s in SIZES[:-1]) + 24
    out = Image.new("RGBA", (width, 2 * (64 * 4 + 120)), (0, 0, 0, 255))
    for row, bg in enumerate([(243, 243, 243, 255), (32, 32, 32, 255)]):
        top = row * (64 * 4 + 120)
        ImageDraw.Draw(out).rectangle([0, top, width, top + 64 * 4 + 119], fill=bg)
        x = 24
        for s, f in zip(SIZES, frames):
            out.alpha_composite(f, (x, top + 20))
            out.alpha_composite(f.resize((s * 4, s * 4), Image.NEAREST), (x, top + 100))
            x += s * 4 + 24
    out.save(path)


def main(out: str) -> None:
    sizes = SIZES
    blobs = [png_entry(render(s)) if s >= 256 else bmp_entry(render(s)) for s in sizes]
    data = struct.pack("<HHH", 0, 1, len(sizes))
    offset = 6 + 16 * len(sizes)
    for s, blob in zip(sizes, blobs):
        dim = 0 if s >= 256 else s
        data += struct.pack("<BBBBHHII", dim, dim, 0, 0, 1, 32, len(blob), offset)
        offset += len(blob)
    data += b"".join(blobs)
    with open(out, "wb") as f:
        f.write(data)


if __name__ == "__main__":
    args = sys.argv[1:]
    if "--sheet" in args:
        i = args.index("--sheet")
        sheet(args[i + 1])
        del args[i:i + 2]
    default = Path(__file__).resolve().parents[2] / "src" / "LobbyBuddy" / "app.ico"
    main(args[0] if args else str(default))
