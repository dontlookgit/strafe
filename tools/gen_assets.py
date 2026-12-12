"""Generate the HUD's procedural images (speed gauge frames + shot dots) as PNGs, no dependencies.

Keycap masters live in assets-src/; these are the parts that need many frames.
Usage: python tools/gen_assets.py <output dir>
"""
import math
import os
import struct
import sys
import zlib

ACCURATE_FRACTION = 0.34          # must match AccuracyModel.AccurateFraction
GAUGE_LEVELS = 40                 # g00..g40 = 0%..100% of weapon max speed
# CS2's center panel draws images at native pixel size (it ignores width/height), so these are final sizes.
GAUGE_W, GAUGE_H = 240, 14
DOT = 14

GREEN = (61, 220, 132)
RED = (255, 92, 92)
YELLOW = (255, 200, 61)
PURPLE = (180, 140, 255)
TRACK = (24, 28, 36)
BORDER = (74, 82, 99)
WHITE = (240, 244, 250)


def write_png(path, w, h, px):
    raw = bytearray()
    for y in range(h):
        raw.append(0)
        for x in range(w):
            raw.extend(px[y * w + x])
    def chunk(tag, data):
        c = struct.pack(">I", len(data)) + tag + data
        return c + struct.pack(">I", zlib.crc32(tag + data) & 0xFFFFFFFF)
    png = b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", w, h, 8, 6, 0, 0, 0))
    png += chunk(b"IDAT", zlib.compress(bytes(raw), 9)) + chunk(b"IEND", b"")
    with open(path, "wb") as f:
        f.write(png)


def over(dst, rgb, a):
    """Alpha-composite colour rgb with coverage a onto premultiplied-free RGBA dst."""
    if a <= 0:
        return dst
    da = dst[3] / 255.0
    oa = a + da * (1 - a)
    if oa <= 0:
        return (0, 0, 0, 0)
    r = tuple(int((rgb[i] * a + dst[i] * da * (1 - a)) / oa + 0.5) for i in range(3))
    return (*r, int(oa * 255 + 0.5))


def sd_round_rect(x, y, cx, cy, hw, hh, r):
    qx, qy = abs(x - cx) - (hw - r), abs(y - cy) - (hh - r)
    return math.hypot(max(qx, 0), max(qy, 0)) + min(max(qx, qy), 0) - r


def cov(d):
    return max(0.0, min(1.0, 0.5 - d))


def gauge(level):
    W, H = GAUGE_W, GAUGE_H
    frac = level / GAUGE_LEVELS
    tx0, tx1, ty0, ty1 = 3, W - 3, 2, H - 2             # track box (marker sticks out 2px above/below)
    cx, cy, hw, hh, r = (tx0 + tx1) / 2, (ty0 + ty1) / 2, (tx1 - tx0) / 2, (ty1 - ty0) / 2, (ty1 - ty0) / 2
    fill_x = tx0 + (tx1 - tx0) * frac
    thr_x = tx0 + (tx1 - tx0) * ACCURATE_FRACTION
    over_thr = frac > ACCURATE_FRACTION
    px = []
    for y in range(H):
        for x in range(W):
            p, q = x + 0.5, y + 0.5
            c = (0, 0, 0, 0)
            d = sd_round_rect(p, q, cx, cy, hw, hh, r)
            c = over(c, BORDER, cov(d))                     # border ring
            c = over(c, TRACK, cov(d + 1.2))                # inner track
            inside = cov(d + 1.6)
            if inside > 0:
                fcov = max(0.0, min(1.0, fill_x - (p - 0.5)))
                if fcov > 0:
                    # below the limit is green; once over it the whole bar turns red
                    col = RED if over_thr and p > thr_x else (GREEN if not over_thr else (110, 200, 140))
                    shade = 1.0 - 0.25 * (q - ty0) / (ty1 - ty0)     # subtle vertical gradient
                    col = tuple(int(v * shade) for v in col)
                    c = over(c, col, inside * fcov)
            # accuracy-limit marker: white tick that sticks out above and below the track
            m = max(0.0, 1.0 - abs(p - thr_x) / 1.2)
            if m > 0:
                c = over(c, WHITE, m)
            px.append(c)
    return W, H, px


def dot(color, diamond=False, hollow=False):
    S = DOT
    R = S / 2 - 1
    px = []
    for y in range(S):
        for x in range(S):
            p, q = x + 0.5 - S / 2, y + 0.5 - S / 2
            d = (abs(p) + abs(q)) / math.sqrt(2) - R * 0.95 if diamond else math.hypot(p, q) - R
            c = (0, 0, 0, 0)
            if hollow:
                c = over(c, BORDER, cov(abs(d + 0.75) - 0.75))
            else:
                c = over(c, tuple(int(v * 0.55) for v in color), cov(d))
                c = over(c, color, cov(d + 1.2))
            px.append(c)
    return S, S, px


def main(out):
    os.makedirs(out, exist_ok=True)
    for i in range(GAUGE_LEVELS + 1):
        write_png(os.path.join(out, f"g{i:02d}.png"), *gauge(i))
    for key, col in (("a", GREEN), ("r", YELLOW), ("m", RED), ("j", PURPLE)):
        write_png(os.path.join(out, f"d{key}.png"), *dot(col))
        write_png(os.path.join(out, f"h{key}.png"), *dot(col, diamond=True))
    write_png(os.path.join(out, "de.png"), *dot(BORDER, hollow=True))
    print("wrote", GAUGE_LEVELS + 1, "gauge frames and 9 dots to", out)


if __name__ == "__main__":
    main(sys.argv[1] if len(sys.argv) > 1 else "assets")
