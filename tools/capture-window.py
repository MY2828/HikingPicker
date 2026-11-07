"""抓取本应用主窗口做视觉校验（纯标准库 ctypes + GDI，无第三方依赖）。

用法：python tools/capture-window.py [输出png路径]
仅用于开发期验证界面，不随程序发布。
"""
import ctypes
import ctypes.wintypes as w
import struct
import sys
import time
import zlib

user32 = ctypes.WinDLL("user32", use_last_error=True)
gdi32 = ctypes.WinDLL("gdi32", use_last_error=True)

# 让本进程感知 DPI，否则 GetWindowRect 返回虚拟化坐标，BitBlt 抓到的只是窗口左上部分。
try:
    ctypes.WinDLL("shcore").SetProcessDpiAwareness(2)
except Exception:
    try:
        user32.SetProcessDPIAware()
    except Exception:
        pass

user32.FindWindowW.argtypes = [w.LPCWSTR, w.LPCWSTR]
user32.FindWindowW.restype = w.HWND
user32.IsWindowVisible.argtypes = [w.HWND]
user32.IsWindowVisible.restype = ctypes.c_bool
user32.GetWindowTextLengthW.argtypes = [w.HWND]
user32.GetWindowTextLengthW.restype = ctypes.c_int
user32.GetWindowTextW.argtypes = [w.HWND, w.LPWSTR, ctypes.c_int]
user32.GetWindowTextW.restype = ctypes.c_int
ENUM_WINDOW_PROC = ctypes.WINFUNCTYPE(ctypes.c_bool, w.HWND, w.LPARAM)
user32.EnumWindows.argtypes = [ENUM_WINDOW_PROC, w.LPARAM]
user32.EnumWindows.restype = ctypes.c_bool
user32.GetWindowRect.argtypes = [w.HWND, ctypes.POINTER(w.RECT)]
user32.GetDC.argtypes = [w.HWND]
user32.GetDC.restype = w.HDC
user32.SetForegroundWindow.argtypes = [w.HWND]
user32.ShowWindow.argtypes = [w.HWND, ctypes.c_int]
user32.SetWindowPos.argtypes = [w.HWND, w.HWND, ctypes.c_int, ctypes.c_int,
                                ctypes.c_int, ctypes.c_int, w.UINT]
gdi32.CreateCompatibleDC.argtypes = [w.HDC]
gdi32.CreateCompatibleDC.restype = w.HDC
gdi32.CreateCompatibleBitmap.argtypes = [w.HDC, ctypes.c_int, ctypes.c_int]
gdi32.CreateCompatibleBitmap.restype = w.HBITMAP
gdi32.SelectObject.argtypes = [w.HDC, w.HGDIOBJ]
gdi32.BitBlt.argtypes = [w.HDC, ctypes.c_int, ctypes.c_int, ctypes.c_int, ctypes.c_int,
                         w.HDC, ctypes.c_int, ctypes.c_int, w.DWORD]
gdi32.GetDIBits.argtypes = [w.HDC, w.HBITMAP, w.UINT, w.UINT, ctypes.c_void_p,
                            ctypes.c_void_p, w.UINT]


class BITMAPINFOHEADER(ctypes.Structure):
    _fields_ = [
        ("biSize", w.DWORD), ("biWidth", ctypes.c_long), ("biHeight", ctypes.c_long),
        ("biPlanes", w.WORD), ("biBitCount", w.WORD), ("biCompression", w.DWORD),
        ("biSizeImage", w.DWORD), ("biXPelsPerMeter", ctypes.c_long),
        ("biYPelsPerMeter", ctypes.c_long), ("biClrUsed", w.DWORD), ("biClrImportant", w.DWORD),
    ]


class BITMAPINFO(ctypes.Structure):
    _fields_ = [("bmiHeader", BITMAPINFOHEADER), ("bmiColors", w.DWORD * 3)]


def png(width, height, rows):
    raw = b"".join(b"\x00" + row for row in rows)

    def chunk(kind, data):
        return struct.pack(">I", len(data)) + kind + data + struct.pack(">I", zlib.crc32(kind + data) & 0xFFFFFFFF)

    return (b"\x89PNG\r\n\x1a\n"
            + chunk(b"IHDR", struct.pack(">IIBBBBB", width, height, 8, 6, 0, 0, 0))
            + chunk(b"IDAT", zlib.compress(raw, 6))
            + chunk(b"IEND", b""))


def find_by_title(keyword):
    """按标题关键字找可见顶层窗口，方便抓图集 / 轨迹地图这类子窗口。"""
    found = []

    @ENUM_WINDOW_PROC
    def callback(hwnd, _):
        if not user32.IsWindowVisible(hwnd):
            return True
        length = user32.GetWindowTextLengthW(hwnd)
        if length <= 0:
            return True
        buf = ctypes.create_unicode_buffer(length + 1)
        user32.GetWindowTextW(hwnd, buf, length + 1)
        if keyword in buf.value:
            found.append(hwnd)
            return False
        return True

    user32.EnumWindows(callback, 0)
    return found[0] if found else 0


def main():
    out = sys.argv[1] if len(sys.argv) > 1 else "tools/window-check.png"
    # 第二个参数可指定窗口标题关键字，例如 "景区图集"
    keyword = sys.argv[2] if len(sys.argv) > 2 else "峦途"
    hwnd = 0
    for _ in range(20):
        hwnd = find_by_title(keyword)
        if not hwnd and keyword == "峦途":
            hwnd = find_by_title("全国登山路线选择器")
        if hwnd:
            break
        time.sleep(0.5)
    if not hwnd:
        print("WINDOW_NOT_FOUND")
        return 2

    user32.ShowWindow(hwnd, 9)       # SW_RESTORE
    user32.SetWindowPos(hwnd, -1, 0, 0, 0, 0, 0x0001 | 0x0002)  # HWND_TOPMOST, 不改位置尺寸
    user32.SetForegroundWindow(hwnd)
    time.sleep(1.5)

    rect = w.RECT()
    user32.GetWindowRect(hwnd, ctypes.byref(rect))
    width, height = rect.right - rect.left, rect.bottom - rect.top
    if width < 100 or height < 100:
        print("BAD_RECT", width, height)
        return 3

    screen = user32.GetDC(0)
    mem = gdi32.CreateCompatibleDC(screen)
    bitmap = gdi32.CreateCompatibleBitmap(screen, width, height)
    gdi32.SelectObject(mem, bitmap)
    gdi32.BitBlt(mem, 0, 0, width, height, screen, rect.left, rect.top, 0x00CC0020)

    bmi = BITMAPINFO()
    bmi.bmiHeader.biSize = ctypes.sizeof(BITMAPINFOHEADER)
    bmi.bmiHeader.biWidth = width
    bmi.bmiHeader.biHeight = -height       # top-down
    bmi.bmiHeader.biPlanes = 1
    bmi.bmiHeader.biBitCount = 32
    bmi.bmiHeader.biCompression = 0
    buf = ctypes.create_string_buffer(width * height * 4)
    ok = gdi32.GetDIBits(mem, bitmap, 0, height, buf, ctypes.byref(bmi), 0)
    if not ok:
        print("GETDIBITS_FAILED")
        return 4

    data = buf.raw
    rows = []
    for y in range(height):
        line = bytearray()
        base = y * width * 4
        for x in range(width):
            b, g, r, a = data[base + x * 4: base + x * 4 + 4]
            line += bytes((r, g, b, 255))
        rows.append(bytes(line))

    user32.SetWindowPos(hwnd, -2, 0, 0, 0, 0, 0x0001 | 0x0002)  # 恢复 HWND_NOTOPMOST
    with open(out, "wb") as f:
        f.write(png(width, height, rows))
    print(f"OK {width}x{height} -> {out}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
