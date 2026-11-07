using Avalonia.Media.Imaging;

namespace HikingPicker.Desktop.Services;

/// <summary>
/// 图片解码与缓存。同一张图在封面、大图、缩略图三种尺寸各缓存一份 Bitmap，
/// 避免切换卡片时反复解码 1920×1080 的图，也避免多个控件各自持有一份副本。
/// Bitmap 创建后视为只读资源，与软件同生命周期，不主动 Dispose。
/// </summary>
public static class PhotoImageLoader
{
    private static readonly object Gate = new();
    private static readonly Dictionary<string, Bitmap> Cache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>decodeWidth 传 null 表示按原始分辨率加载（图集大图用）。</summary>
    public static Bitmap? Load(string? path, int? decodeWidth = null)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return null;
        var key = path + "|" + (decodeWidth?.ToString() ?? "full");
        lock (Gate)
        {
            if (Cache.TryGetValue(key, out var cached)) return cached;
            try
            {
                using var stream = File.OpenRead(path);
                var bitmap = decodeWidth is > 0
                    ? Bitmap.DecodeToWidth(stream, decodeWidth.Value)
                    : new Bitmap(stream);
                Cache[key] = bitmap;
                return bitmap;
            }
            catch (Exception)
            {
                // 单个坏文件不让界面崩，回退到无图状态
                return null;
            }
        }
    }

    /// <summary>重新检索图片后清掉对应文件的旧解码结果，避免缓存住旧图。</summary>
    public static void Invalidate(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        lock (Gate)
        {
            foreach (var key in Cache.Keys.Where(k => k.StartsWith(path + "|", StringComparison.OrdinalIgnoreCase)).ToList())
                Cache.Remove(key);
        }
    }
}
