namespace HikingPicker.BLL;

public enum CityFilter
{
    All,
    Zhongshan,
    Zhuhai
}

public enum SortMode
{
    Default,
    ByDuration,
    ByElevation,
    ByName,
    ByPopularity
}

/// <summary>一次筛选的全部条件，作为值对象从 UI 层传给业务层。</summary>
public sealed class HikeQuery
{
    public CityFilter City { get; init; } = CityFilter.All;

    /// <summary>城市/地区名称精确匹配（省份联动下拉使用）；null 或空表示不限。</summary>
    public string? CityName { get; init; }

    /// <summary>只保留 city 与 province 同名的省级/跨省线路。</summary>
    public bool ProvinceLevelOnly { get; init; }

    /// <summary>省级行政区精确匹配；null 或空表示不限。</summary>
    public string? Province { get; init; }

    /// <summary>大区精确匹配；null 或空表示不限。</summary>
    public string? Region { get; init; }

    public int? Level { get; init; }
    public IReadOnlySet<string> Tags { get; init; } = new HashSet<string>();

    /// <summary>季节：全部季节 / 春 / 夏 / 秋 / 冬 / 四季皆宜。</summary>
    public string? Season { get; init; }

    /// <summary>参考热度档：全部热度 / 热门（70+） / 小众（50–69） / 冷门（<50）。</summary>
    public string? PopularityTier { get; init; }

    /// <summary>地形难度：全部地形 / 平缓步道 / 常规山径 / 陡坡登高 / 长线穿越 / 险道野路。</summary>
    public string? Terrain { get; init; }

    /// <summary>轨迹来源：全部轨迹 / 含实测 GPS / 仅示意走向。</summary>
    public string? TrackSource { get; init; }

    public string Keyword { get; init; } = string.Empty;
    public SortMode Sort { get; init; } = SortMode.Default;
}
