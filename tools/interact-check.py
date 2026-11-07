"""开发期验证：模拟鼠标点击，分别截取「单击卡片展开详情」和「软件内地图」两个状态。

坐标为相对窗口左上角的物理像素（截图 2062x1436 时的观测值），
按窗口实际宽度做等比缩放，避免硬编码 DPI。
"""
import ctypes
import ctypes.wintypes as w
import importlib.util
import os
import sys
import time

OUT_DIR = os.path.dirname(os.path.abspath(__file__))
_spec = importlib.util.spec_from_file_location("cw", os.path.join(OUT_DIR, "capture-window.py"))
cw = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(cw)

user32 = cw.user32
gdi32 = cw.gdi32


def find_window():
    for _ in range(20):
        hwnd = user32.FindWindowW(None, "全国登山路线选择器")
        if hwnd:
            return hwnd
        time.sleep(0.5)
    raise RuntimeError("WINDOW_NOT_FOUND")


def rect_of(hwnd):
    r = w.RECT()
    user32.GetWindowRect(hwnd, ctypes.byref(r))
    return r


def click(hwnd, x, y, scale):
    r = rect_of(hwnd)
    sx = r.left + int(x * scale)
    sy = r.top + int(y * scale)
    user32.SetCursorPos(sx, sy)
    user32.mouse_event(0x0002, 0, 0, 0, 0)  # LEFTDOWN
    time.sleep(0.08)
    user32.mouse_event(0x0004, 0, 0, 0, 0)  # LEFTUP


def grab(hwnd, path):
    r = rect_of(hwnd)
    width, height = r.right - r.left, r.bottom - r.top
    screen = user32.GetDC(0)
    mem = gdi32.CreateCompatibleDC(screen)
    bitmap = gdi32.CreateCompatibleBitmap(screen, width, height)
    gdi32.SelectObject(mem, bitmap)
    gdi32.BitBlt(mem, 0, 0, width, height, screen, r.left, r.top, 0x00CC0020)

    bmi = cw.BITMAPINFO()
    bmi.bmiHeader.biSize = ctypes.sizeof(cw.BITMAPINFOHEADER)
    bmi.bmiHeader.biWidth = width
    bmi.bmiHeader.biHeight = -height
    bmi.bmiHeader.biPlanes = 1
    bmi.bmiHeader.biBitCount = 32
    bmi.bmiHeader.biCompression = 0
    buf = ctypes.create_string_buffer(width * height * 4)
    gdi32.GetDIBits(mem, bitmap, 0, height, buf, ctypes.byref(bmi), 0)

    data = buf.raw
    rows = []
    for y in range(height):
        line = bytearray()
        base = y * width * 4
        for x in range(width):
            b, g, red, _ = data[base + x * 4: base + x * 4 + 4]
            line += bytes((red, g, b, 255))
        rows.append(bytes(line))
    with open(path, "wb") as f:
        f.write(cw.png(width, height, rows))
    print("saved", path, f"{width}x{height}")


def main():
    hwnd = find_window()
    user32.ShowWindow(hwnd, 9)
    user32.SetWindowPos(hwnd, -1, 0, 0, 0, 0, 0x0001 | 0x0002)
    user32.SetForegroundWindow(hwnd)
    time.sleep(1.2)

    r = rect_of(hwnd)
    scale = (r.right - r.left) / 2062.0
    print("window physical width:", r.right - r.left, "scale:", round(scale, 3))

    # 0) 上一次运行可能停留在地图页签，先回到「线路卡片」
    click(hwnd, 110, 663, scale)
    time.sleep(0.7)

    # 1) 点第一行左侧卡片正中（走 Border 的 PointerPressed）
    tx, ty = (float(sys.argv[1]), float(sys.argv[2])) if len(sys.argv) > 2 else (294, 850)
    click(hwnd, tx, ty, scale)
    time.sleep(0.35)
    click(hwnd, tx, ty, scale)
    time.sleep(1.0)
    grab(hwnd, os.path.join(OUT_DIR, "check-detail.png"))

    # 2) 点「软件内地图（离线）」页签 → 应显示自绘点位地图
    click(hwnd, 280, 663, scale)
    time.sleep(1.2)
    grab(hwnd, os.path.join(OUT_DIR, "check-map.png"))

    user32.SetWindowPos(hwnd, -2, 0, 0, 0, 0, 0x0001 | 0x0002)
    print("done")


if __name__ == "__main__":
    main()
