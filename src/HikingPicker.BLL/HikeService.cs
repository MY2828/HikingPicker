using HikingPicker.DAL;
using HikingPicker.Models;

namespace HikingPicker.BLL;

/// <summary>业务逻辑层：筛选、排序、随机挑、候选清单与分享文本。</summary>
public sealed class HikeService
{
    private static readonly string[] PreferredTags =
    {
        // 新增的「风景路线」维度放在最前面，方便一键只看全国风景路线。
        "风景路线", "4A景区", "实测轨迹", "峡谷", "海岸", "梯田", "沙漠", "红叶", "湿地",
        "看城", "看海", "看澳门", "日落", "亲子", "夜爬", "花木",
        "水库", "人文", "野路", "溯溪", "海岛", "缆车", "观星",
        "古道", "雪山", "云海", "日出", "森林", "草甸",
        "步道", "开放数据", "世界遗产", "宗教", "长城",
        "丹霞", "喀斯特", "草原", "湖泊", "瀑布", "露营", "红色", "民族"
    };

    private readonly IHikeRepository _repository;
    private readonly IStarStore _starStore;
    private readonly HashSet<string> _stars;
    private readonly Random _random = new();

    public HikeService(IHikeRepository repository, IStarStore starStore)
    {
        _repository = repository;
        _starStore = starStore;
        _stars = new HashSet<string>(starStore.Load(), StringComparer.Ordinal);
    }

    /// <summary>动态取当前全量数据，在线检索或导入后无需重建 Service。</summary>
    public IReadOnlyList<HikeSpot> All => _repository.GetAll();

    public IReadOnlyList<string> AllTags
    {
        get
        {
            var used = All.SelectMany(s => s.Tags).Distinct(StringComparer.Ordinal).ToHashSet(StringComparer.Ordinal);
            return PreferredTags.Where(used.Contains).Distinct(StringComparer.Ordinal)
                .Concat(used.Where(t => !PreferredTags.Contains(t)).OrderBy(t => t, StringComparer.CurrentCulture))
                .ToList();
        }
    }

    public IReadOnlyList<string> ProvinceOptions =>
        new[] { "全部省份" }.Concat(ProvinceCatalog.Names).ToList();

    /// <summary>城市下拉的哨兵值：只显示省级/跨省线路（city 与 province 同名）。</summary>
    public const string ProvinceLevelCity = "省级线路";

    /// <summary>
    /// 按当前省份派生城市选项。选「全部省份」时给出所有已知城市；
    /// 指定省份时只给该省的城市，长距离国家森林步道归到「省级线路」。
    /// </summary>
    public IReadOnlyList<string> CityOptionsFor(string? province)
    {
        var scoped = string.IsNullOrWhiteSpace(province) || province == "全部省份"
            ? All
            : All.Where(s => s.Province == province);

        var names = scoped
            .Select(s => s.City?.Trim() ?? string.Empty)
            .Where(c => !string.IsNullOrEmpty(c) && c != province)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(c => c, StringComparer.CurrentCulture)
            .ToList();

        var result = new List<string> { "全部城市" };
        result.AddRange(names);
        if (scoped.Any(s => !string.IsNullOrWhiteSpace(s.City) && s.City == s.Province))
            result.Add(ProvinceLevelCity);
        return result;
    }

    public IReadOnlySet<string> Stars => _stars;

    public List<HikeSpot> Query(HikeQuery query)
    {
        var keyword = (query.Keyword ?? string.Empty).Trim();

        IEnumerable<HikeSpot> result = All.Where(spot =>
            MatchesCity(spot, query.City)
            && (string.IsNullOrWhiteSpace(query.CityName) || spot.City == query.CityName)
            && (!query.ProvinceLevelOnly || spot.City == spot.Province)
            && (string.IsNullOrWhiteSpace(query.Province) || spot.Province == query.Province)
            && (string.IsNullOrWhiteSpace(query.Region) || spot.Region == query.Region)
            && (!query.Level.HasValue || spot.Level == query.Level.Value)
            && (query.Tags.Count == 0 || spot.Tags.Any(query.Tags.Contains))
            && HikeInsights.MatchesSeason(spot, query.Season)
            && HikeInsights.MatchesPopularity(spot, query.PopularityTier)
            && (string.IsNullOrWhiteSpace(query.Terrain) || query.Terrain == "全部地形" || spot.Terrain == query.Terrain)
            && HikeInsights.MatchesTrackSource(spot, query.TrackSource)
            && (keyword.Length == 0 || MatchesKeyword(spot, keyword)));

        result = query.Sort switch
        {
            SortMode.ByDuration => result.OrderBy(s => s.Hours),
            SortMode.ByElevation => result.OrderByDescending(s => s.Elevation ?? 0),
            SortMode.ByName => result.OrderBy(s => s.Name, StringComparer.CurrentCulture),
            SortMode.ByPopularity => result.OrderByDescending(s => s.Popularity)
                .ThenBy(s => s.Level).ThenBy(s => s.Name, StringComparer.CurrentCulture),
            _ => result.OrderBy(s => s.Level).ThenBy(s => s.Hours).ThenBy(s => s.Province, StringComparer.CurrentCulture)
        };

        return result.ToList();
    }

    public HikeSpot? PickRandom(IReadOnlyList<HikeSpot> pool) =>
        pool.Count == 0 ? null : pool[_random.Next(pool.Count)];

    public HikeSpot? Find(string name) => All.FirstOrDefault(s => string.Equals(s.Name, name, StringComparison.Ordinal));

    public bool IsStarred(string name) => _stars.Contains(name);

    public void ToggleStar(string name)
    {
        if (!_stars.Add(name)) _stars.Remove(name);
        Persist();
    }

    public void RemoveStar(string name)
    {
        if (_stars.Remove(name)) Persist();
    }

    public void ClearStars()
    {
        _stars.Clear();
        Persist();
    }

    /// <summary>把用户导入的线路交给数据层持久化（BLL 不直接做文件 IO）。</summary>
    public void ImportSpots(IEnumerable<HikeSpot> spots) => _repository.Import(spots);

    public IReadOnlyList<HikeSpot> ImportFromFiles(IEnumerable<string> paths)
    {
        var imported = new List<HikeSpot>();
        foreach (var path in paths)
        {
            var items = path.EndsWith(".gpx", StringComparison.OrdinalIgnoreCase)
                ? HikeImportExport.FromGpx(path)
                : path.EndsWith(".csv", StringComparison.OrdinalIgnoreCase)
                    ? HikeImportExport.FromCsv(path)
                    : Array.Empty<HikeSpot>();
            imported.AddRange(items);
        }
        if (imported.Count > 0) _repository.Import(imported);
        return imported;
    }

    public void ExportCsv(string path, IEnumerable<HikeSpot> spots) => HikeImportExport.ToCsv(path, spots);

    public void ExportGpx(string path, HikeSpot spot) => HikeImportExport.ToGpx(path, spot);

    public string BuildShareText()
    {
        var list = All.Where(s => _stars.Contains(s.Name)).ToList();
        if (list.Count == 0) return string.Empty;

        var lines = list.Select((s, i) =>
            $"{i + 1}. {s.Name}（{s.LocationText} {s.Area}）｜{s.LevelText}｜" +
            $"{(s.Elevation.HasValue ? "海拔 " + s.Elevation.Value + "m｜" : string.Empty)}{s.DistanceText}\n" +
            $"   看点：{s.Description}\n" +
            $"   导航：{s.NavPoint}\n" +
            $"   来源：{s.Source}");

        return "全国登山路线 · 我的候选清单\n\n" + string.Join("\n\n", lines) +
               "\n\n注：海拔与耗时为公开资料参考值，出发前请核实开放与管制信息。";
    }

    private void Persist() => _starStore.Save(_stars.OrderBy(n => n, StringComparer.CurrentCulture));

    private static bool MatchesCity(HikeSpot spot, CityFilter filter) => filter switch
    {
        CityFilter.Zhongshan => spot.City == "中山",
        CityFilter.Zhuhai => spot.City == "珠海",
        _ => true
    };

    private static bool MatchesKeyword(HikeSpot spot, string keyword)
    {
        var haystack = string.Concat(
            spot.Name, spot.City, spot.Area, spot.Province, spot.Region, spot.Source,
            spot.Description, spot.NavPoint, spot.StartPoint, spot.EndPoint,
            string.Concat(spot.Tags));
        return haystack.Contains(keyword, StringComparison.OrdinalIgnoreCase);
    }
}
