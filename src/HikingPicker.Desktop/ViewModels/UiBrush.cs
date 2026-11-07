using Avalonia.Media;

namespace HikingPicker.Desktop.ViewModels;

/// <summary>缓存画刷，避免每次刷新卡片都创建新对象。</summary>
internal static class UiBrush
{
    private static readonly Dictionary<string, IBrush> Cache = new(StringComparer.OrdinalIgnoreCase);

    public static IBrush Get(string hex)
    {
        if (!Cache.TryGetValue(hex, out var brush))
        {
            brush = new SolidColorBrush(Color.Parse(hex));
            Cache[hex] = brush;
        }
        return brush;
    }
}
