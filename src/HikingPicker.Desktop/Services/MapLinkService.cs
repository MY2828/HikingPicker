using System.Diagnostics;
using HikingPicker.Models;

namespace HikingPicker.Desktop.Services;

/// <summary>
/// 对外地图出口统一使用腾讯地图 URI API（国内合规地图服务）。
/// 采用关键词检索而非坐标参数：无需在客户端内置任何 key，也不涉及坐标偏移问题；
/// 若后续改为传坐标，必须先转换为 GCJ-02 火星坐标。
/// 本工具自身只绘制轨迹折线，不加载任何地图瓦片、不绘制行政边界。
/// </summary>
public static class MapLinkService
{
    private const string Referer = "HikingPicker";

    public static string BuildSearchUrl(HikeSpot spot)
    {
        var keyword = string.IsNullOrWhiteSpace(spot.Province) || spot.Province == spot.Name
            ? spot.Name
            : $"{spot.Name} {spot.Province}";
        var region = string.IsNullOrWhiteSpace(spot.Province) ? string.Empty : spot.Province;

        return $"https://apis.map.qq.com/uri/v1/search" +
               $"?keyword={Uri.EscapeDataString(keyword)}" +
               $"&region={Uri.EscapeDataString(region)}" +
               $"&referer={Uri.EscapeDataString(Referer)}";
    }

    public static bool TryOpen(HikeSpot spot)
    {
        try
        {
            Process.Start(new ProcessStartInfo(BuildSearchUrl(spot)) { UseShellExecute = true });
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }
}
