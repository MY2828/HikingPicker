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
    ByName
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
    public string Keyword { get; init; } = string.Empty;
    public SortMode Sort { get; init; } = SortMode.Default;
}
