# -*- coding: utf-8 -*-
"""
生成内置「意境示意图」素材（1920x1080 JPEG）。

这些图不是任何景区的实景照片，只用于离线 / 无图时的视觉兜底。
界面必须标注「意境示意图 · 非景区实景」，不得当作景区照片使用。

用法： python tools/build-backdrops.py
输出： src/HikingPicker.Desktop/Assets/Backdrops/backdrop-<key>.jpg
"""
from __future__ import annotations

import math
import zlib
from pathlib import Path

import numpy as np
from PIL import Image, ImageDraw, ImageFilter

W, H = 1920, 1080
OUT = Path(__file__).resolve().parents[1] / "src" / "HikingPicker.Desktop" / "Assets" / "Backdrops"


def stable(text: str) -> int:
    """Python 内置 hash 每次进程会随机化，会让素材不可复现，改用 crc32。"""
    return zlib.crc32(text.encode("utf-8"))

# 每类地貌：天空上下色、山脊由远到近的颜色、雾色、太阳位置与颜色、是否有水面
THEMES = {
    "danxia": dict(
        sky=((252, 198, 150), (255, 236, 199)), fog=(255, 224, 196),
        ridges=["#C98A6B", "#B96A4C", "#9E4A38", "#80332C", "#5E2824"],
        sun=(1400, 300, 92, (255, 246, 214)), water=False, pines=False,
        note="丹霞赤壁"),
    "karst": dict(
        sky=((168, 212, 228), (238, 246, 235)), fog=(226, 240, 235),
        ridges=["#A9C7B6", "#86B09A", "#63927F", "#43735F", "#2C5546"],
        sun=(460, 268, 74, (255, 250, 226)), water=True, pines=True,
        note="喀斯特峰林"),
    "alpine": dict(
        sky=((126, 178, 222), (240, 232, 202)), fog=(235, 240, 236),
        ridges=["#9DAFB0", "#889E8C", "#748C68", "#5D774F", "#435C3C"],
        sun=(1500, 250, 88, (255, 243, 205)), water=False, pines=False,
        note="高山草甸云海"),
    "snow": dict(
        sky=((92, 148, 204), (214, 236, 250)), fog=(226, 239, 250),
        ridges=["#B9CFE0", "#9FBBD4", "#829FBE", "#6480A3", "#425978"],
        sun=(520, 240, 70, (255, 252, 240)), water=False, pines=False,
        note="雪山冰川"),
    "forest": dict(
        sky=((168, 204, 188), (240, 240, 208)), fog=(223, 236, 218),
        ridges=["#8FAE90", "#719471", "#567A58", "#3B6144", "#274632"],
        sun=(1480, 220, 62, (255, 248, 214)), water=False, pines=True,
        note="森林步道"),
    "coast": dict(
        sky=((126, 190, 224), (255, 234, 198)), fog=(226, 238, 240),
        ridges=["#8FB3BE", "#6E98A8", "#4E7C91", "#366075", "#24485B"],
        sun=(420, 280, 86, (255, 244, 208)), water=True, pines=False,
        note="海岸岬角"),
    "terrace": dict(
        sky=((255, 196, 138), (255, 240, 202)), fog=(250, 230, 198),
        ridges=["#C9A46A", "#B08A50", "#8E7444", "#6E6039", "#4C4A2E"],
        sun=(1440, 262, 78, (255, 247, 214)), water=True, pines=False,
        note="梯田村落"),
    "canyon": dict(
        sky=((166, 204, 218), (246, 238, 212)), fog=(226, 234, 226),
        ridges=["#A8A08A", "#8E8A70", "#787358", "#5E6248", "#404B39"],
        sun=(1380, 210, 56, (255, 250, 228)), water=True, pines=False,
        note="峡谷瀑布"),
    "autumn": dict(
        sky=((248, 196, 148), (255, 238, 206)), fog=(250, 228, 198),
        ridges=["#D1A06C", "#BE8149", "#A35C33", "#834226", "#5D3320"],
        sun=(1480, 288, 84, (255, 246, 212)), water=False, pines=True,
        note="秋色红叶"),
    "lake": dict(
        sky=((150, 198, 224), (240, 244, 226)), fog=(228, 240, 238),
        ridges=["#A8C3BC", "#87AEA4", "#678F88", "#48736E", "#305651"],
        sun=(520, 258, 78, (255, 250, 226)), water=True, pines=True,
        note="高原湖泊"),
}


def hexrgb(value: str) -> np.ndarray:
    value = value.lstrip("#")
    return np.array([int(value[i:i + 2], 16) for i in (0, 2, 4)], dtype=np.float32)


def smooth_1d(values: np.ndarray, radius: int) -> np.ndarray:
    kernel = np.ones(radius * 2 + 1, dtype=np.float32)
    kernel /= kernel.sum()
    padded = np.pad(values, (radius, radius), mode="edge")
    return np.convolve(padded, kernel, mode="same")[radius:-radius]


def ridge_curve(seed: int, base_y: float, amp: float, sharp: float) -> np.ndarray:
    """确定性山脊线：低频起伏 + 中频尖峰，模拟不同地貌的轮廓。"""
    rng = np.random.default_rng(seed)
    knots = rng.uniform(-1.0, 1.0, 26)
    low = np.interp(np.linspace(0, 25, W), np.arange(26), knots)
    low = smooth_1d(low, 46)
    x = np.linspace(0, 1, W)
    mid = np.sin(2 * math.pi * (sharp * x + seed * 0.13)) * 0.45
    mid += np.sin(2 * math.pi * (sharp * 2.7 * x + seed * 0.31)) * 0.2
    return base_y + amp * (low * 0.8 + mid * 0.35)


def build(key: str, cfg: dict) -> Image.Image:
    top, bottom = (np.array(c, dtype=np.float32) for c in cfg["sky"])
    t = np.linspace(0, 1, H, dtype=np.float32)[:, None, None]
    sky = top[None, None, :] * (1 - t) + bottom[None, None, :] * t
    img = np.broadcast_to(sky, (H, W, 3)).copy()

    # 太阳光晕：径向渐变叠加，避免生硬的圆边
    sx, sy, sr, sun_color = cfg["sun"]
    yy, xx = np.mgrid[0:H, 0:W].astype(np.float32)
    dist = np.sqrt((xx - sx) ** 2 + (yy - sy) ** 2)
    glow = np.clip(1 - dist / (sr * 7.5), 0, 1) ** 2.2
    img += glow[..., None] * (np.array(sun_color, np.float32) * 0.30)
    disk = np.clip((sr - dist) / 2.0, 0, 1)
    img = img * (1 - disk[..., None]) + np.array(sun_color, np.float32) * disk[..., None]

    # 远到近五层山脊；远处叠雾做大气透视
    fog = np.array(cfg["fog"], np.float32)
    for i, color in enumerate(cfg["ridges"]):
        base_y = 400 + i * 118
        amp = 62 + i * 20
        curve = ridge_curve(1000 + i * 37 + stable(key) % 97, base_y, amp, 1.2 + i * 0.45)
        mask = (yy >= curve[None, :])
        shade = hexrgb(color)
        # 同层内自上而下略微加深，山体不至于像纯色纸片
        depth = np.clip((yy - curve[None, :]) / (H - curve[None, :] + 1), 0, 1)[..., None]
        layer = shade[None, None, :] * (1 - 0.16 * depth)
        haze = (0.30 - i * 0.065) * (1 - depth * 0.5)
        layer = layer * (1 - haze) + fog[None, None, :] * haze
        img = np.where(mask[..., None], layer, img)

    # 云海：几条水平雾带，用低频噪声打散边缘
    rng = np.random.default_rng(4242 + stable(key) % 500)
    for band_y, strength in ((690, 0.34), (790, 0.24)):
        wobble = smooth_1d(rng.uniform(-1, 1, 40), 3)
        wobble = np.interp(np.linspace(0, 39, W), np.arange(40), wobble) * 26
        centre = band_y + wobble[None, :]
        alpha = np.clip(1 - np.abs(yy - centre) / 78, 0, 1) ** 1.7 * strength
        img = img * (1 - alpha[..., None]) + fog[None, None, :] * alpha[..., None]

    img = np.clip(img, 0, 255).astype(np.uint8)
    canvas = Image.fromarray(img, "RGB")

    # 水面：下半部镜像倒影 + 波纹，湖泊 / 海岸 / 梯田水面专用
    if cfg["water"]:
        water_top = 838
        reflection = canvas.crop((0, water_top - 240, W, water_top))
        reflection = reflection.transpose(Image.Transpose.FLIP_TOP_BOTTOM)
        reflection = reflection.filter(ImageFilter.GaussianBlur(7))
        reflection = Image.blend(reflection, Image.new("RGB", reflection.size, (70, 110, 120)), 0.32)
        canvas.paste(reflection, (0, water_top))
        d = ImageDraw.Draw(canvas, "RGBA")
        for k in range(46):
            y = water_top + 8 + k * 5
            if y >= H:
                break
            alpha = int(30 * (1 - k / 46))
            x0 = int(rng.uniform(0, W * 0.7))
            d.line((x0, y, x0 + int(rng.uniform(90, 460)), y), fill=(255, 255, 255, alpha), width=2)

    # 前景松树剪影（左右下角），纯矢量绘制，避免照片感误导
    if cfg["pines"]:
        d = ImageDraw.Draw(canvas, "RGBA")
        for side, px, scale in ((0, 120, 1.15), (0, 300, 0.72), (1, W - 150, 1.0), (1, W - 330, 0.62)):
            trunk = 980
            d.rectangle((px - 6 * scale, trunk, px + 6 * scale, H), fill=(18, 40, 34, 225))
            for tier in range(6):
                cy = 960 - tier * 66 * scale
                half = (128 - tier * 15) * scale
                d.polygon([(px, cy - 108 * scale), (px - half, cy + 30 * scale),
                           (px + half, cy + 30 * scale)], fill=(20, 48, 38, 232))

    # 轻微胶片颗粒，减少大面积渐变的塑料感
    grain = rng.normal(0, 2.6, (H, W, 1)).astype(np.float32)
    arr = np.clip(np.asarray(canvas).astype(np.float32) + grain, 0, 255).astype(np.uint8)
    return Image.fromarray(arr, "RGB")


def main() -> None:
    OUT.mkdir(parents=True, exist_ok=True)
    total = 0
    for key, cfg in THEMES.items():
        path = OUT / f"backdrop-{key}.jpg"
        build(key, cfg).save(path, "JPEG", quality=88, optimize=True, subsampling=0)
        total += path.stat().st_size
        print(f"{path.name:28s} {cfg['note']:10s} {path.stat().st_size / 1024:7.0f} KB")
    print(f"共 {len(THEMES)} 张，合计 {total / 1024 / 1024:.2f} MB → {OUT}")


if __name__ == "__main__":
    main()
