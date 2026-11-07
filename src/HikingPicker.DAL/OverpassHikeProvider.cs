using System.Globalization;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using HikingPicker.Models;

namespace HikingPicker.DAL;

/// <summary>
/// 通过 Overpass API 读取 OpenStreetMap 的徒步路线关系。
/// 合规说明：这里只取 ODbL 开放的路线元数据与几何点，用于本地自绘轨迹示意图；
/// 不请求、不渲染、不缓存任何地图瓦片，也不绘制行政边界或国界。
/// 对外地图展示统一走国内合规地图服务。
/// 镜像按国内实测连通性排序，单个请求单独超时，失败即回退离线库。
/// </summary>
public sealed class OverpassHikeProvider : IOnlineHikeProvider
{
    private static readonly string[] Mirrors = LoadMirrors();

    private static readonly HttpClient Client = new() { Timeout = Timeout.InfiniteTimeSpan };

    /// <summary>
    /// 默认镜像之外，允许用户在 %LOCALAPPDATA%\HikingPicker\overpass-endpoints.txt
    /// 里每行写一个自己可用的 Overpass 端点（例如自建代理或全球镜像），会优先尝试。
    /// </summary>
    private static string[] LoadMirrors()
    {
        string[] defaults =
        {
            "https://overpass.osm.ch/api/interpreter",
            "https://overpass.kumi.systems/api/interpreter",
            "https://overpass-api.de/api/interpreter"
        };

        try
        {
            var path = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "HikingPicker", "overpass-endpoints.txt");
            if (!File.Exists(path)) return defaults;

            var custom = File.ReadAllLines(path)
                .Select(line => line.Trim())
                .Where(line => line.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                .ToArray();
            return custom.Length == 0 ? defaults : custom.Concat(defaults).Distinct().ToArray();
        }
        catch (Exception)
        {
            return defaults;
        }
    }

    public async Task<OnlineQueryResult> QueryByProvinceAsync(ProvinceInfo province, CancellationToken ct = default)
    {
        var ql = "[out:json][timeout:12];" +
                 $"relation[\"route\"~\"^(hiking|foot)$\"](around:{province.RadiusKm * 1000},{province.Lat.ToString(CultureInfo.InvariantCulture)},{province.Lon.ToString(CultureInfo.InvariantCulture)});" +
                 "out center;";

        var lastError = "未知错误";
        foreach (var mirror in Mirrors)
        {
            try
            {
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cts.CancelAfter(TimeSpan.FromSeconds(14));
                using var content = new FormUrlEncodedContent(new[] { new KeyValuePair<string, string>("data", ql) });
                using var response = await Client.PostAsync(mirror, content, cts.Token);
                response.EnsureSuccessStatusCode();
                var json = await response.Content.ReadAsStringAsync(cts.Token);
                var spots = ParseRelations(json, province);
                return new OnlineQueryResult(true, $"{province.Name}：在线补充 {spots.Count} 条", spots);
            }
            catch (OperationCanceledException)
            {
                if (ct.IsCancellationRequested)
                    return new OnlineQueryResult(false, "检索已取消", Array.Empty<HikeSpot>());
                lastError = "镜像响应超时";
            }
            catch (Exception ex)
            {
                lastError = ex is HttpRequestException ? "网络不可达" : ex.Message;
            }
        }

        return new OnlineQueryResult(false, $"在线检索不可用（{lastError}），已回退离线库", Array.Empty<HikeSpot>());
    }

    public async Task<IReadOnlyList<TrackPoint>> FetchTrackAsync(long relationId, CancellationToken ct = default)
    {
        var ql = $"[out:json][timeout:20];relation({relationId});way(r);out geom;";
        foreach (var mirror in Mirrors)
        {
            try
            {
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cts.CancelAfter(TimeSpan.FromSeconds(22));
                using var content = new FormUrlEncodedContent(new[] { new KeyValuePair<string, string>("data", ql) });
                using var response = await Client.PostAsync(mirror, content, cts.Token);
                response.EnsureSuccessStatusCode();
                var json = await response.Content.ReadAsStringAsync(cts.Token);
                return ParseGeometry(json);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch { /* 换下一个镜像 */ }
        }
        return Array.Empty<TrackPoint>();
    }

    private static List<HikeSpot> ParseRelations(string json, ProvinceInfo province)
    {
        var result = new List<HikeSpot>();
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("elements", out var elements)) return result;

        foreach (var el in elements.EnumerateArray())
        {
            if (!el.TryGetProperty("id", out var idEl)) continue;
            var id = idEl.GetInt64();
            var tags = el.TryGetProperty("tags", out var t) ? t : default;

            string Tag(string key) => tags.ValueKind == JsonValueKind.Object
                                      && tags.TryGetProperty(key, out var v)
                                      && v.ValueKind == JsonValueKind.String
                ? v.GetString() ?? string.Empty
                : string.Empty;

            var name = Tag("name");
            if (string.IsNullOrWhiteSpace(name)) name = Tag("name:zh");
            if (string.IsNullOrWhiteSpace(name)) name = Tag("ref");
            if (string.IsNullOrWhiteSpace(name)) continue;

            var distanceKm = ParseDistance(Tag("distance"));
            double? lat = null, lon = null;
            if (el.TryGetProperty("center", out var center))
            {
                if (center.TryGetProperty("lat", out var la)) lat = la.GetDouble();
                if (center.TryGetProperty("lon", out var lo)) lon = lo.GetDouble();
            }

            var network = Tag("network");
            var from = Tag("from");
            var to = Tag("to");
            var description = Tag("description");
            if (string.IsNullOrWhiteSpace(description))
            {
                var bits = new[] { network, Tag("operator"), Tag("symbol") }.Where(s => !string.IsNullOrWhiteSpace(s));
                description = bits.Any()
                    ? "OSM 开放步道数据 · " + string.Join(" · ", bits)
                    : "来自 OpenStreetMap 的徒步线路元数据，里程与路况请出发前核实。";
            }

            result.Add(new HikeSpot
            {
                Name = name,
                City = string.Empty,
                Area = string.IsNullOrWhiteSpace(network) ? "OSM 步道" : network,
                Province = province.Name,
                Region = province.Region,
                Source = "开放数据",
                Duration = distanceKm.HasValue ? $"约 {distanceKm.Value:0.#}km" : "里程未标注",
                Hours = distanceKm.HasValue ? distanceKm.Value / 4.0 : 0,
                Level = distanceKm is > 20 ? 4 : distanceKm is > 8 ? 3 : 2,
                Tags = new List<string> { "开放数据", "步道" },
                Description = description,
                NavPoint = BuildNavPoint(from, to, id),
                IsNew = true,
                DistanceKm = distanceKm,
                Latitude = lat,
                Longitude = lon,
                OsmRelationId = id
            });
        }

        return result.Take(120).ToList();
    }

    private static string BuildNavPoint(string from, string to, long id)
    {
        var route = string.Join(" → ", new[] { from, to }.Where(s => !string.IsNullOrWhiteSpace(s)));
        return route.Length > 0 ? route : "见 OSM 关系 " + id;
    }

    private static List<TrackPoint> ParseGeometry(string json)
    {
        var points = new List<TrackPoint>();
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("elements", out var elements)) return points;

        foreach (var el in elements.EnumerateArray())
        {
            if (!el.TryGetProperty("geometry", out var geometry)) continue;
            foreach (var p in geometry.EnumerateArray())
            {
                if (!p.TryGetProperty("lat", out var la) || !p.TryGetProperty("lon", out var lo)) continue;
                points.Add(new TrackPoint { Latitude = la.GetDouble(), Longitude = lo.GetDouble() });
                if (points.Count >= 6000) return points;
            }
        }
        return points;
    }

    private static double? ParseDistance(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var digits = new StringBuilder();
        foreach (var ch in raw)
        {
            if (char.IsDigit(ch) || ch == '.') digits.Append(ch);
            else if (digits.Length > 0) break;
        }
        return double.TryParse(digits.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var km) && km > 0
            ? km
            : null;
    }
}
