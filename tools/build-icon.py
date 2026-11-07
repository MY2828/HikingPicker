"""生成登山主题的多尺寸 Windows .ico（纯标准库，无第三方依赖）。

图形：圆角深绿渐变底 + 日出 + 远近雪峰 + 盘山小径。
先渲染 768x768 主图，再按整数块降采样到 16/24/32/48/64/128/256，
最后写成经典 32bpp DIB 格式的 ICO（比 PNG 帧兼容面更广，Avalonia 也能读）。
运行：python tools/build-icon.py
"""
import math
import os
import struct
import zlib

S = 768
SIZES = [16, 24, 32, 48, 64, 128, 256]
ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
ICO_PATH = os.path.join(ROOT, "src", "HikingPicker.Desktop", "Assets", "app.ico")
PNG_PATH = os.path.join(ROOT, "tools", "app-icon-preview.png")

BG_TL = (10, 84, 68)
BG_BR = (32, 168, 126)
SUN = (255, 211, 107)
SUN_GLOW = (255, 224, 150)
FAR_MOUNTAIN = (118, 205, 176)
PEAK_LIGHT = (242, 252, 247)
PEAK_SHADE = (186, 226, 208)
SNOW = (255, 255, 255)
TRAIL = (255, 214, 150)
BASE = (8, 74, 58)


def mix(a, b, t):
    return tuple(round(a[i] + (b[i] - a[i]) * t) for i in range(3))


def tri(px, py, ax, ay, bx, by, cx, cy):
    def sign(x1, y1, x2, y2, x3, y3):
        return (x1 - x3) * (y2 - y3) - (x2 - x3) * (y1 - y3)

    d1 = sign(px, py, ax, ay, bx, by)
    d2 = sign(px, py, bx, by, cx, cy)
    d3 = sign(px, py, cx, cy, ax, ay)
    has_neg = d1 < 0 or d2 < 0 or d3 < 0
    has_pos = d1 > 0 or d2 > 0 or d3 > 0
    return not (has_neg and has_pos)


def rounded(x, y, r=0.19):
    cx = min(max(x, r), 1 - r)
    cy = min(max(y, r), 1 - r)
    return (x - cx) ** 2 + (y - cy) ** 2 <= r * r


def render_master():
    rows = []
    for iy in range(S):
        y = iy / S
        row = []
        for ix in range(S):
            x = ix / S

            # 背景：对角渐变（圆角外也保留同色，避免降采样时边缘发黑）
            color = mix(BG_TL, BG_BR, 0.5 * (x + y))

            # 日晕 + 太阳
            d = math.hypot(x - 0.715, y - 0.285)
            if d < 0.155:
                color = mix(color, SUN_GLOW, 0.35 * (1 - d / 0.155))
            if d < 0.108:
                color = SUN

            # 远山
            if tri(x, y, -0.05, 0.88, 0.33, 0.345, 0.72, 0.88):
                color = FAR_MOUNTAIN

            # 主峰：左亮右暗，形成山脊立体感
            if tri(x, y, 0.59, 0.155, 0.99, 0.90, 0.59, 0.90):
                color = PEAK_SHADE
            if tri(x, y, 0.19, 0.90, 0.59, 0.155, 0.59, 0.90):
                color = PEAK_LIGHT

            # 雪盖（带一点锯齿边）
            if tri(x, y, 0.495, 0.335, 0.59, 0.155, 0.685, 0.335):
                color = SNOW
            if tri(x, y, 0.53, 0.35, 0.555, 0.315, 0.58, 0.35):
                color = SNOW
            if tri(x, y, 0.605, 0.355, 0.63, 0.325, 0.655, 0.355):
                color = SNOW

            # 盘山小径：沿 y 反解参数，O(1) 判定
            t = (0.985 - y) / 0.53
            if 0.0 <= t <= 1.0 and y > 0.44:
                path_x = 0.425 + 0.16 * t + 0.021 * math.sin(3.4 * math.pi * t)
                if abs(x - path_x) < 0.011:
                    color = TRAIL

            # 底部深色地平带
            if y > 0.885:
                color = BASE

            alpha = 255 if rounded(x, y) else 0
            row.append((color[0], color[1], color[2], alpha))
        rows.append(row)
    return rows


def downsample(master, size):
    k = S // size
    out = []
    for by in range(size):
        row = []
        for bx in range(size):
            r = g = b = a = 0
            for dy in range(k):
                src_row = master[by * k + dy]
                for dx in range(k):
                    px = src_row[bx * k + dx]
                    r += px[0]
                    g += px[1]
                    b += px[2]
                    a += px[3]
            n = k * k
            row.append((r // n, g // n, b // n, a // n))
        out.append(row)
    return out


def make_dib(rows):
    w = h = len(rows)
    header = struct.pack("<IiiHHIIiiII", 40, w, h * 2, 1, 32, 0, 0, 0, 0, 0, 0)
    body = bytearray()
    for y in range(h - 1, -1, -1):
        for (r, g, b, a) in rows[y]:
            body += bytes((b, g, r, a))
    mask_row_bytes = ((w + 31) // 32) * 4
    body += bytes(mask_row_bytes * h)
    return header + bytes(body)


def make_ico(frames):
    out = bytearray(struct.pack("<HHH", 0, 1, len(frames)))
    offset = 6 + 16 * len(frames)
    for size, data in frames:
        out += struct.pack(
            "<BBBBHHII",
            0 if size == 256 else size,
            0 if size == 256 else size,
            0, 0, 1, 32, len(data), offset,
        )
        offset += len(data)
    for _, data in frames:
        out += data
    return bytes(out)


def make_png(rows):
    w = h = len(rows)
    raw = b"".join(b"\x00" + bytes(v for px in row for v in px) for row in rows)

    def chunk(kind, data):
        return struct.pack(">I", len(data)) + kind + data + struct.pack(">I", zlib.crc32(kind + data) & 0xFFFFFFFF)

    return (
        b"\x89PNG\r\n\x1a\n"
        + chunk(b"IHDR", struct.pack(">IIBBBBB", w, h, 8, 6, 0, 0, 0))
        + chunk(b"IDAT", zlib.compress(raw, 9))
        + chunk(b"IEND", b"")
    )


def main():
    master = render_master()
    frames = []
    for size in SIZES:
        rows = downsample(master, size)
        frames.append((size, make_dib(rows)))

    os.makedirs(os.path.dirname(ICO_PATH), exist_ok=True)
    with open(ICO_PATH, "wb") as f:
        f.write(make_ico(frames))
    with open(PNG_PATH, "wb") as f:
        f.write(make_png(downsample(master, 256)))

    print("ICO:", ICO_PATH, os.path.getsize(ICO_PATH), "bytes")
    print("sizes:", ", ".join(str(s) for s in SIZES))
    print("PNG preview:", PNG_PATH)


if __name__ == "__main__":
    main()
