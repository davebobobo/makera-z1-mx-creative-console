#!/usr/bin/env python3
"""Compose the rendered key PNGs into the design previews.

usage: python3 compose.py <keys dir from Render.dll> <design out dir>
Writes sheet_all_states.png, keypad_mock.png (+ keypad.png, the same without the caption, for the README)
and small_50px.png.
"""
import os
import sys

from PIL import Image, ImageDraw, ImageFont

KEYS = sys.argv[1] if len(sys.argv) > 1 else "keys"
OUT = sys.argv[2] if len(sys.argv) > 2 else os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "..", "docs", "images")
os.makedirs(OUT, exist_ok=True)

FONT_DIR = "/usr/share/fonts/opentype/inter/"


def font(size, weight="Regular"):
    try:
        return ImageFont.truetype(FONT_DIR + f"Inter-{weight}.otf", size)
    except OSError:
        return ImageFont.load_default()


PAGE = (14, 15, 17)
INK = (230, 232, 236)
MUTED = (130, 136, 145)

manifest = []
with open(os.path.join(KEYS, "manifest.tsv"), encoding="utf-8") as f:
    for line in f:
        line = line.rstrip("\n")
        if line:
            manifest.append(line.split("\t"))


def key(name, px):
    return Image.open(os.path.join(KEYS, str(px), name + ".png")).convert("RGBA")


# ---------------------------------------------------------------- key shapes

def shape_mask(size, big_corner=None, small=0.08, big=0.22, ss=4):
    """Mask of a physical key: small radius on every corner, big radius on one outer corner ('tl' or 'tr')."""
    s = size * ss
    m = Image.new("L", (s, s), 0)
    ImageDraw.Draw(m).rounded_rectangle([0, 0, s - 1, s - 1], radius=int(s * small), fill=255)
    if big_corner:
        b = Image.new("L", (s, s), 0)
        corners = (big_corner == "tl", big_corner == "tr", False, False)
        ImageDraw.Draw(b).rounded_rectangle([0, 0, s - 1, s - 1], radius=int(s * big), fill=255, corners=corners)
        m = Image.composite(m, Image.new("L", (s, s), 0), b)
    return m.resize((size, size), Image.LANCZOS)


def safe_overlay(img):
    """Draw the safe area: 12 % inset, top corners rounded 13 %, plus the 25 % worst-case key corner."""
    s = img.width
    ov = Image.new("RGBA", img.size, (0, 0, 0, 0))
    d = ImageDraw.Draw(ov)
    ins = -(-s * 12 // 100)
    r = s * 0.13
    d.rounded_rectangle([ins, ins, s - ins - 1, s - ins - 1], radius=int(r), outline=(0, 230, 255, 255), width=1,
                        corners=(True, True, False, False))
    big = int(s * 0.25)
    d.rounded_rectangle([0, 0, s - 1, s - 1], radius=big, outline=(255, 60, 200, 200), width=1,
                        corners=(True, True, False, False))
    return Image.alpha_composite(img, ov)


# ---------------------------------------------------------------- 1. sheet with every state

def sheet():
    tile = 116
    gap_x, cap_h, per_row, margin = 18, 30, 8, 28
    groups = []
    for g, n, c in manifest:
        if not groups or groups[-1][0] != g:
            groups.append((g, []))
        groups[-1][1].append((n, c))
    groups.append(("Safe area (cyan: content limit, 12 % inset + 13 % top radius; magenta: 25 % worst-case key corner)",
                   [(n, c) for n, c in [("axis_x_sel", "X selected"), ("step_0.005", "0.005"), ("home", "home"),
                                        ("status_Connecting", "CONNECTING"), ("settings_Ready", "settings"),
                                        ("zero_XYZ", "zero XYZ"), ("gozero_armed", "armed"), ("dial_z", "dial")]]))
    rows = []
    for g, items in groups:
        for i in range(0, len(items), per_row):
            rows.append((g if i == 0 else None, items[i:i + per_row], g.startswith("Safe")))
    title_h = 26
    width = margin * 2 + per_row * tile + (per_row - 1) * gap_x
    height = margin + 54 + sum((title_h if t else 0) + tile + cap_h for t, _, _ in rows) + margin
    page = Image.new("RGB", (width, height), PAGE)
    d = ImageDraw.Draw(page)
    d.text((margin, margin - 6), "Z1 Jog key art · all keys and states at 116 px (as returned by KeyArt)", font=font(20, "SemiBold"), fill=INK)
    d.text((margin, margin + 22), "Cera Compact Pro (bundled with Logi Plugin Service) · grid: primary centre 44 %, bottom baseline 79 %",
           font=font(13), fill=MUTED)
    y = margin + 54
    for title, items, overlay in rows:
        if title:
            d.text((margin, y + 4), title, font=font(14, "SemiBold"), fill=(255, 122, 0))
            y += title_h
        for i, (n, c) in enumerate(items):
            x = margin + i * (tile + gap_x)
            img = key(n, 116)
            if overlay:
                img = safe_overlay(img)
            page.paste(img, (x, y), img)
            d.text((x + tile / 2, y + tile + 6), c, font=font(11), fill=MUTED, anchor="ma")
        y += tile + cap_h
    page.save(os.path.join(OUT, "sheet_all_states.png"))


# ---------------------------------------------------------------- 2./3. keypad mocks

PAGE1 = ["axis_x_sel", "axis_y", "axis_z",
         "step_0.01", "step_0.1_sel", "step_1",
         "status_Ready", "hold", "stop"]
PAGE2 = ["zero_XY", "zero_Z", "zup",
         "home", "gozero", "unlock",
         "settings_Ready", "resume", "axis_a"]
CORNERS = ["tl", None, "tr", None, None, None, None, None, None]


def keypad(names, px, scale):
    k = px * scale
    gap = int(round(k * 0.19))
    pad = int(round(k * 0.30))
    w = pad * 2 + k * 3 + gap * 2
    body = Image.new("RGBA", (w, w), (0, 0, 0, 0))
    ss = 4
    bm = Image.new("L", (w * ss, w * ss), 0)
    ImageDraw.Draw(bm).rounded_rectangle([0, 0, w * ss - 1, w * ss - 1], radius=int(w * ss * 0.11), fill=255)
    bm = bm.resize((w, w), Image.LANCZOS)
    body.paste((38, 39, 43, 255), (0, 0), bm)
    inner = Image.new("L", (w * ss, w * ss), 0)
    o = int(pad * 0.45) * ss
    ImageDraw.Draw(inner).rounded_rectangle([o, o, w * ss - 1 - o, w * ss - 1 - o], radius=int(w * ss * 0.08), fill=255)
    inner = inner.resize((w, w), Image.LANCZOS)
    body.paste((22, 23, 26, 255), (0, 0), inner)
    for i, n in enumerate(names):
        r, c = divmod(i, 3)
        img = key(n, px)
        if scale != 1:
            img = img.resize((k, k), Image.LANCZOS if scale < 3 else Image.NEAREST)
        mask = shape_mask(k, CORNERS[i])
        x = pad + c * (k + gap)
        y = pad + r * (k + gap)
        # key cap rim
        rim = shape_mask(k + 4, CORNERS[i])
        body.paste((58, 60, 66, 255), (x - 2, y - 2), rim)
        body.paste(img, (x, y), mask)
    return body


def mocks():
    scale = 2
    m1 = keypad(PAGE1, 116, scale)
    m2 = keypad(PAGE2, 116, scale)
    gap = 60
    top = 80
    w = m1.width * 2 + gap + 80
    h = m1.height + top + 70
    page = Image.new("RGB", (w, h), (232, 233, 235))
    d = ImageDraw.Draw(page)
    d.text((40, 24), "MX Creative Keypad mock · 116 px keys shown at 2x · real key shapes (big radius on the outer top corners)",
           font=font(20, "SemiBold"), fill=(30, 30, 34))
    page.paste(m1, (40, top), m1)
    page.paste(m2, (40 + m1.width + gap, top), m2)
    d.text((40 + m1.width / 2, top + m1.height + 16), "Page 1 · jog", font=font(18, "Medium"), fill=(60, 62, 68), anchor="ma")
    d.text((40 + m1.width * 1.5 + gap, top + m1.height + 16), "Page 2 · setup", font=font(18, "Medium"), fill=(60, 62, 68), anchor="ma")
    page.save(os.path.join(OUT, "keypad_mock.png"))
    page.crop((0, 62, page.width, page.height)).save(os.path.join(OUT, "keypad.png"))


def small():
    a1 = keypad(PAGE1, 50, 1)
    a2 = keypad(PAGE2, 50, 1)
    b1 = keypad(PAGE1, 50, 4)
    b2 = keypad(PAGE2, 50, 4)
    pad, gap = 40, 40
    w = pad * 2 + b1.width * 2 + gap
    h = 90 + a1.height + 70 + b1.height + 60
    page = Image.new("RGB", (w, h), (232, 233, 235))
    d = ImageDraw.Draw(page)
    d.text((pad, 24), "50 px keys · actual size (top) and 4x nearest-neighbour (bottom, every LCD pixel visible)",
           font=font(20, "SemiBold"), fill=(30, 30, 34))
    page.paste(a1, (pad, 80), a1)
    page.paste(a2, (pad + a1.width + 30, 80), a2)
    y = 80 + a1.height + 50
    page.paste(b1, (pad, y), b1)
    page.paste(b2, (pad + b1.width + gap, y), b2)
    page.save(os.path.join(OUT, "small_50px.png"))


sheet()
mocks()
small()
print("written to", OUT)
