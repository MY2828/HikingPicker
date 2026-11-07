using System.Text.Json.Serialization;

namespace HikingPicker.Models;

/// <summary>一座山头或一条徒步线路。字段兼容最初的 hiking.json，新增字段均有默认值。</summary>
public sealed class HikeSpot
{
    public string Name { get; set; } = string.Empty;
    public string City { get; set; } = string.Empty;
    public string Area { get; set; } = string.Empty;
    public int? Elevation { get; set; }
    public string Duration { get; set; } = string.Empty;
    public double Hours { get; set; }
    public int Level { get; set; }
    public List<string> Tags { get; set; } = new();
    public string Description { get; set; } = string.Empty;
    public string NavPoint { get; set; } = string.Empty;
    public bool IsNew { get; set; }

    /// <summary>省级行政区，例如「广东」「四川」「中国台湾」。</summary>
    public string Province { get; set; } = string.Empty;

    /// <summary>大区：华北 / 东北 / 华东 / 华中 / 华南 / 西南 / 西北 / 港澳台。</summary>
    public string Region { get; set; } = string.Empty;

    /// <summary>数据来源：国家林草局 / 开放数据 / 攻略整理 / 县域 A 级景区整理 / 自建导入。</summary>
    public string Source { get; set; } = "攻略整理";

    /// <summary>景区等级标记，例如「4A景区」；县域名录条目专用，普通线路为空。</summary>
    public string Grade { get; set; } = string.Empty;

    /// <summary>适宜季节（春 / 夏 / 秋 / 冬 / 四季），由看点标签与描述推导，属运行时派生数据。</summary>
    [JsonIgnore]
    public List<string> Seasons { get; set; } = new();

    /// <summary>参考热度 0–100：离线估算分，不是实时浏览量。由公开信号与名称稳定值推导。</summary>
    [JsonIgnore]
    public int Popularity { get; set; }

    /// <summary>地形难度分类：平缓步道 / 常规山径 / 陡坡登高 / 长线穿越 / 险道野路。</summary>
    [JsonIgnore]
    public string Terrain { get; set; } = string.Empty;

    /// <summary>是否至少挂了一条导入的实测 GPS 轨迹（区别于示意走向）。</summary>
    [JsonIgnore]
    public bool HasMeasuredRoute => Routes.Any(r => r.IsMeasured);

    public string SeasonText => Seasons.Count == 0 ? "四季" : string.Join(" / ", Seasons);

    public string GradeText => string.IsNullOrWhiteSpace(Grade) ? string.Empty : Grade;

    public string PopularityText => $"参考热度 {Popularity}";

    /// <summary>线路总里程（km），山头类可为空。</summary>
    public double? DistanceKm { get; set; }

    /// <summary>参考中心点（WGS-84），仅用于轨迹定位与地图检索辅助，非精确测绘坐标。</summary>
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }

    /// <summary>
    /// 坐标是否为「城市范围内的示意定位」。原 54 条中山/珠海数据只有文字地名、没有测绘坐标，
    /// 数据层会按城市中心加确定性偏移补一个示意点，仅用于地图分布展示，不代表真实山体位置。
    /// </summary>
    public bool IsApproximateLocation { get; set; }

    /// <summary>坐标性质说明，直接显示在详情面板与地图上。</summary>
    public string CoordinateKindText => !HasCoordinate ? "暂无坐标" :
        IsApproximateLocation ? "城市范围示意定位（非精确山体坐标）" : "公开资料参考坐标";

    /// <summary>长距离步道的起点与终点。</summary>
    public string StartPoint { get; set; } = string.Empty;
    public string EndPoint { get; set; } = string.Empty;

    /// <summary>国家森林步道公布批次（1 / 2 / 3）。</summary>
    public int? Batch { get; set; }

    /// <summary>OSM 关系 ID，仅在线检索得到的线路才有，用于按需拉取轨迹几何。</summary>
    public long? OsmRelationId { get; set; }

    /// <summary>轨迹点，只有导入 GPX 或在线拉取的线路才有。</summary>
    public List<TrackPoint> TrackPoints { get; set; } = new();

    /// <summary>
    /// 可选的登山路线（示意走向 + 用户导入的实测轨迹）。由数据层 RouteCatalog 在载入时挂上，
    /// 属于运行时派生数据，不写回 JSON 数据文件。
    /// </summary>
    [JsonIgnore]
    public List<HikeRoute> Routes { get; set; } = new();

    [JsonIgnore]
    public HikeRoute? DefaultRoute => Routes.FirstOrDefault();

    [JsonIgnore]
    public bool HasRoutes => Routes.Count > 0;

    public string LevelText => Level switch
    {
        1 => "散步",
        2 => "轻松",
        3 => "进阶",
        4 => "硬核",
        _ => "未分级"
    };

    public string ElevationText => Elevation.HasValue ? $"海拔 {Elevation.Value}m" : "低丘 / 步道";
    public string FlagText => IsNew ? "新增" : "上轮";

    public bool HasTrack => TrackPoints.Count > 1;
    public bool HasCoordinate => Latitude.HasValue && Longitude.HasValue;
    public bool IsOfficialTrail => Batch.HasValue;

    public string SourceBadgeText => Source switch
    {
        "国家林草局" => "官方步道",
        "国家体育总局" => "官方步道",
        "风景路线整理" => "风景路线",
        "县域 A 级景区整理" => "县域 4A",
        "开放数据" => "OSM",
        "自建导入" => "我导入的",
        _ => "攻略整理"
    };

    /// <summary>是否属于新增的全国风景徒步路线库。</summary>
    public bool IsScenicRoute => Source is "风景路线整理" or "国家体育总局" or "县域 A 级景区整理";

    public string LocationText =>
        string.IsNullOrEmpty(Province) ? City :
        string.IsNullOrEmpty(City) || City == Province ? Province : $"{Province} · {City}";

    public string DistanceText => DistanceKm.HasValue ? $"全长 {DistanceKm.Value:0.#}km" : Duration;
    public string TrackCountText => $"{TrackPoints.Count} 个轨迹点";
}
