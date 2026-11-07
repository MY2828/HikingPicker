namespace HikingPicker.Models;

/// <summary>
/// 一座山 / 一条线路下面的具体「登山路线」。离线库里的是程序化生成的示意走向，
/// 用户导入 GPX 后生成的才是实测 GPS 轨迹（IsMeasured = true）。
/// </summary>
public sealed class HikeRoute
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;

    /// <summary>往返 / 环线 / 穿越 / 实测。</summary>
    public string Kind { get; set; } = string.Empty;
    public string Note { get; set; } = string.Empty;

    public double DistanceKm { get; set; }
    public double AscentM { get; set; }
    public double Hours { get; set; }
    public int Level { get; set; }

    /// <summary>登山口海拔（米）。</summary>
    public double StartAlt { get; set; }

    /// <summary>终点海拔（米）：往返/环线回到起点，穿越到另一侧垭口。</summary>
    public double EndAlt { get; set; }

    /// <summary>路线最高点海拔（米）。</summary>
    public double HighAlt { get; set; }

    /// <summary>true = 来自导入 GPX 的真实轨迹；false = 示意走向，非导航依据。</summary>
    public bool IsMeasured { get; set; }

    /// <summary>完整折线（含中间点）。NamedWaypoints 从这里挑出带名字的路标。</summary>
    public List<RouteWaypoint> Waypoints { get; set; } = new();

    public IEnumerable<RouteWaypoint> NamedWaypoints => Waypoints.Where(w => !string.IsNullOrWhiteSpace(w.Name));

    public string MetaText =>
        $"{Kind}　·　{DistanceKm:0.#} km　·　爬升 {AscentM:0} m　·　约 {Hours:0.#} h";

    /// <summary>海拔自洽说明：登山口 → 最高点 → 终点，用来核对「爬升」与剖面是否一致。</summary>
    public string AltText => HighAlt > 0
        ? $"海拔　登山口 {StartAlt:0} m → 最高 {HighAlt:0} m → 终点 {EndAlt:0} m"
        : string.Empty;

    public string BadgeText => IsMeasured ? "实测 GPS" : "示意走向";

    public string LevelText => Level switch
    {
        1 => "散步", 2 => "轻松", 3 => "进阶", 4 => "硬核", _ => "未分级"
    };
}

/// <summary>路线上的一个点；带 Name 的为路标，其余只是折线采样点。</summary>
public sealed class RouteWaypoint
{
    public string Name { get; set; } = string.Empty;
    public string Kind { get; set; } = string.Empty;
    public double Latitude { get; set; }
    public double Longitude { get; set; }
    public double Elevation { get; set; }
    public double DistanceKm { get; set; }

    public string Label => string.IsNullOrWhiteSpace(Name)
        ? string.Empty
        : $"{Name} · {DistanceKm:0.0} km";
}
