"""用 PrintWindow 直接抓目标窗口内容（不依赖屏幕前台状态），用于锁屏场景的界面校验。

用法：python tools/capture-print.py [输出png路径] [窗口标题关键字]
"""
import ctypes
import ctypes.wintypes as w
import struct
import sys
import zlib

ctypes.WinDLL("shcore").SetProcessDpiAwareness(2)

u = ctypes.WinDLL("user32", use_last_error=True)
g = ctypes.WinDLL("gdi32", use_last_error=True)
u.FindWindowW.argtypes = [w.LPCWSTR, w.LPCWSTR]
u.FindWindowW.restype = w.HWND
u.GetWindowRect.argtypes = [w.HWND, ctypes.POINTER(w.RECT)]
u.PrintWindow.argtypes = [w.HWND, w.HDC, w.UINT]
u.GetDC.argtypes = [w.HWND]
u.GetDC.restype = w.HDC
g.CreateCompatibleDC.argtypes = [w.HDC]
g.CreateCompatibleDC.restype = w.HDC
g.CreateCompatibleBitmap.argtypes = [w.HDC, ctypes.c_int, ctypes.c_int]
g.CreateCompatibleBitmap.restype = w.HBITMAP
g.SelectObject.argtypes = [w.HDC, w.HGDIOBJ]
g.GetDIBits.argtypes = [w.HDC, w.HBITMAP, w.UINT, w.UINT, ctypes.c_void_p,
                        ctypes.c_void_p, w.UINT]


class BITMAPINFOHEADER(ctypes.Structure):
    _fields_ = [("biSize", w.DWORD), ("biWidth", ctypes.c_long), ("biHeight", ctypes.c_long),
                ("biPlanes", w.WORD), ("biBitCount", w.WORD), ("biCompression", w.DWORD),
                ("biSizeImage", w.DWORD), ("biXPelsPerMeter", ctypes.c_long),
                ("biYPelsPerMeter", ctypes.c_long), ("biClrUsed", w.DWORD),
                ("biClrImportant", w.DWORD)]


class BITMAPINFO(ctypes.Structure):
    _fields_ = [("bmiHeader", BITMAPINFOHEADER), ("bmiColors", w.DWORD * 3)]


def png(width, height, rows):
    raw = b"".join(b"\x00" + r for r in rows)

    def chunk(kind, data):
        return (struct.pack(">I", len(data)) + kind + data +
                struct.pack(">I", zlib.crc32(kind + data) & 0xFFFFFFFF))

    return (b"\x89PNG\r\n\x1a\n" +
            chunk(b"IHDR", struct.pack(">IIBBBBB", width, height, 8, 6, 0, 0, 0)) +
            chunk(b"IDAT", zlib.compress(raw, 6)) + chunk(b"IEND", b""))


def main():
    out = sys.argv[1] if len(sys.argv) > 1 else "tools/print-check.png"
    title = sys.argv[2] if len(sys.argv) > 2 else "峦途 · 全国登山路线选择器"
    hwnd = u.FindWindowW(None, title)
    if not hwnd:
        print("WINDOW_NOT_FOUND")
        return 2

    rect = w.RECT()
    u.GetWindowRect(hwnd, ctypes.byref(rect))
    width, height = rect.right - rect.left, rect.bottom - rect.top

    screen = u.GetDC(0)
    mem = g.CreateCompatibleDC(screen)
    bitmap = g.CreateCompatibleBitmap(screen, width, height)
    g.SelectObject(mem, bitmap)
    ok = u.PrintWindow(hwnd, mem, 0x00000002)  # PW_RENDERFULLCONTENT

    bmi = BITMAPINFO()
    bmi.bmiHeader.biSize = ctypes.sizeof(BITMAPINFOHEADER)
    bmi.bmiHeader.biWidth = width
    bmi.bmiHeader.biHeight = -height
    bmi.bmiHeader.biPlanes = 1
    bmi.bmiHeader.biBitCount = 32
    bmi.bmiHeader.biCompression = 0
    buf = ctypes.create_string_buffer(width * height * 4)
    g.GetDIBits(mem, bitmap, 0, height, buf, ctypes.byref(bmi), 0)

    data = buf.raw
    rows = []
    for y in range(height):
        line = bytearray()
        base = y * width * 4
        for x in range(width):
            b, gr, r, a = data[base + x * 4: base + x * 4 + 4]
            line += bytes((r, gr, b, 255))
        rows.append(bytes(line))

    with open(out, "wb") as f:
        f.write(png(width, height, rows))
    print(f"OK PrintWindow={ok} {width}x{height} -> {out}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
