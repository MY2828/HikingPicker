using System.Reflection;
using System.Text;
using System.Text.Json;
using HikingPicker.Models;

namespace HikingPicker.DAL;

/// <summary>
/// 合并五路数据：程序目录 Data\hiking.json（原中山珠海）、Data\national.json（全国山头与官方步道）、
/// Data\scenic.json（全国风景徒步路线）、%LOCALAPPDATA%\HikingPicker\imported.json（用户导入）、
/// osm-cache.json（在线结果缓存）。前三份找不到外部文件时回退到程序集内嵌资源，
/// 保证单文件拷走也能运行。
/// </summary>
public sealed class JsonHikeRepository : IHikeRepository
{
    private const string LocalResource = "HikingPicker.DAL.Data.hiking.json";
    private const string NationalResource = "HikingPicker.DAL.Data.national.json";
    private const string ScenicResource = "HikingPicker.DAL.Data.scenic.json";

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    private readonly object _gate = new();
    private readonly List<HikeSpot> _spots;
    private readonly string _importedPath;
    private readonly string _cachePath;

    public JsonHikeRepository()
    {
        var store = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "HikingPicker");
        Directory.CreateDirectory(store);
        _importedPath = Path.Combine(store, "imported.json");
        _cachePath = Path.Combine(store, "osm-cache.json");

        var raw = new List<HikeSpot>();
        raw.AddRange(LoadBundled("hiking.json", LocalResource));
        raw.AddRange(LoadBundled("national.json", NationalResource));
        raw.AddRange(LoadBundled("scenic.json", ScenicResource));
        raw.AddRange(LoadPlain(_importedPath));
        raw.AddRange(LoadPlain(_cachePath));

        _spots = Deduplicate(raw);
        foreach (var spot in _spots) Normalize(spot);
    }

    public IReadOnlyList<HikeSpot> GetAll()
    {
        lock (_gate) return _spots.ToList();
    }

    public void AddOrReplace(IEnumerable<HikeSpot> spots)
    {
        lock (_gate)
        {
            foreach (var spot in spots)
            {
                if (string.IsNullOrWhiteSpace(spot.Name)) continue;
                Normalize(spot);
                var index = _spots.FindIndex(s => s.Name == spot.Name);
                if (index >= 0) _spots[index] = spot;
                else _spots.Add(spot);
            }
        }
    }

    public void Import(IEnumerable<HikeSpot> spots)
    {
        var list = spots.ToList();
        foreach (var spot in list) spot.Source = "自建导入";
        AddOrReplace(list);
        PersistImported();
    }

    public IReadOnlyList<HikeSpot> GetImported()
    {
        lock (_gate) return _spots.Where(s => s.Source == "自建导入").ToList();
    }

    public bool RemoveImported(string name)
    {
        bool removed;
        lock (_gate) removed = _spots.RemoveAll(s => s.Name == name && s.Source == "自建导入") > 0;
        if (removed) PersistImported();
        return removed;
    }

    public void SaveOnlineCache(IEnumerable<HikeSpot> spots)
    {
        try
        {
            var json = JsonSerializer.Serialize(spots.ToList(), Options);
            File.WriteAllText(_cachePath, json, Encoding.UTF8);
        }
        catch (IOException) { /* 缓存写失败不影响主流程 */ }
        catch (UnauthorizedAccessException) { }
    }

    public IReadOnlyList<HikeSpot> LoadOnlineCache() => LoadPlain(_cachePath);

    private void PersistImported()
    {
        try
        {
            File.WriteAllText(_importedPath, JsonSerializer.Serialize(GetImported(), Options), Encoding.UTF8);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static IReadOnlyList<HikeSpot> LoadBundled(string fileName, string resourceName)
    {
        var external = Path.Combine(AppContext.BaseDirectory, "Data", fileName);
        if (File.Exists(external))
            return Deserialize(File.ReadAllText(external, Encoding.UTF8));

        using var stream = typeof(JsonHikeRepository).Assembly.GetManifestResourceStream(resourceName);
        if (stream is null) return Array.Empty<HikeSpot>();
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return Deserialize(reader.ReadToEnd());
    }

    private static IReadOnlyList<HikeSpot> LoadPlain(string path)
    {
        if (!File.Exists(path)) return Array.Empty<HikeSpot>();
        try { return Deserialize(File.ReadAllText(path, Encoding.UTF8)); }
        catch (IOException) { return Array.Empty<HikeSpot>(); }
        catch (JsonException) { return Array.Empty<HikeSpot>(); }
        catch (UnauthorizedAccessException) { return Array.Empty<HikeSpot>(); }
    }

    private static IReadOnlyList<HikeSpot> Deserialize(string json) =>
        JsonSerializer.Deserialize<List<HikeSpot>>(json, Options) ?? new List<HikeSpot>();

    private static List<HikeSpot> Deduplicate(IEnumerable<HikeSpot> raw)
    {
        var map = new Dictionary<string, HikeSpot>(StringComparer.Ordinal);
        foreach (var spot in raw)
        {
            if (string.IsNullOrWhiteSpace(spot.Name)) continue;
            if (!map.TryGetValue(spot.Name, out var existing)
                || Rank(spot) > Rank(existing)
                || (Rank(spot) == Rank(existing) && spot.TrackPoints.Count >= existing.TrackPoints.Count))
                map[spot.Name] = spot;
        }
        return map.Values.ToList();
    }

    private static int Rank(HikeSpot spot) => spot.Source switch
    {
        "自建导入" => 4,
        "国家林草局" => 3,
        "攻略整理" => 2,
        "开放数据" => 1,
        _ => 2
    };

    /// <summary>兼容最初的 54 条数据：补上省份、大区、来源和示意坐标。</summary>
    private static void Normalize(HikeSpot spot)
    {
        if (string.IsNullOrWhiteSpace(spot.Source)) spot.Source = "攻略整理";
        if (string.IsNullOrWhiteSpace(spot.Province))
            spot.Province = spot.City is "中山" or "珠海" ? "广东" : string.Empty;
        if (string.IsNullOrWhiteSpace(spot.Region))
            spot.Region = ProvinceCatalog.RegionOf(spot.Province);
        FillApproximateCoordinate(spot);
        RouteCatalog.Attach(spot);
    }

    private static readonly Dictionary<string, (double Lat, double Lon)> CityCenters = new(StringComparer.Ordinal)
    {
        ["中山"] = (22.52, 113.38),
        ["珠海"] = (22.27, 113.58)
    };

    /// <summary>
    /// 原始清单里部分条目只有文字地名、没有坐标。这里按城市/省份参考中心加一个
    /// 由名称决定的稳定偏移，只用于在软件内画分布示意点，绝不冒充测绘坐标。
    /// 是否示意由 IsApproximateLocation 标记，界面上会如实说明。
    /// </summary>
    private static void FillApproximateCoordinate(HikeSpot spot)
    {
        if (spot.HasCoordinate) return;

        double lat, lon, spread;
        if (CityCenters.TryGetValue(spot.City, out var city))
        {
            lat = city.Lat;
            lon = city.Lon;
            spread = 1.0;
        }
        else
        {
            var province = ProvinceCatalog.Find(spot.Province);
            if (province is null) return;
            lat = province.Lat;
            lon = province.Lon;
            spread = 2.2;
        }

        var hash = StableHash(spot.Name);
        var dLat = ((hash & 0xFF) / 255.0 - 0.5) * 0.28 * spread;
        var dLon = (((hash >> 8) & 0xFF) / 255.0 - 0.5) * 0.44 * spread;
        spot.Latitude = Math.Round(lat + dLat, 6);
        spot.Longitude = Math.Round(lon + dLon, 6);
        spot.IsApproximateLocation = true;
    }

    private static uint StableHash(string text)
    {
        unchecked
        {
            uint hash = 2166136261;
            foreach (var ch in text)
            {
                hash ^= ch;
                hash *= 16777619;
            }
            return hash;
        }
    }
}
