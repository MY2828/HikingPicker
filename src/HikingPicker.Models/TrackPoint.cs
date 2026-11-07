namespace HikingPicker.Models;

/// <summary>轨迹上的一个点。坐标一律为 WGS-84；仅用于自绘轨迹示意图，不叠加任何地图底图。</summary>
public sealed class TrackPoint
{
    public double Latitude { get; set; }
    public double Longitude { get; set; }
    public double? Elevation { get; set; }
}
