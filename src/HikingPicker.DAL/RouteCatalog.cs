using System.Reflection;
using System.Text;
using System.Text.Json;
using HikingPicker.Models;

namespace HikingPicker.DAL;

/// <summary>
/// 把 routes.json 里的相对形态叠加到线路参考点，生成可在地图里画的完整路线。
/// 用户导入的真实 GPX 轨迹会额外生成一条「实测 GPS 轨迹」并排在最前面。
/// </summary>
public static class RouteCatalog
{
    private const string ResourceName = "HikingPicker.DAL.Data.routes.json";

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private static readonly Lazy<Dictionary<string, List<RouteShape>>> Shapes = new(Load);

    public static string Notice { get; private set; } =
        "示意线路走向，非实测 GPS 轨迹，不可作为导航依据。";

    public static int ShapeCount => Shapes.Value.Count;

    /// <summary>给一条线路挂上可选路线；重复调用不会叠加。</summary>
    public static void Attach(HikeSpot spot)
    {
        if (spot is null || !spot.HasCoordinate) return;
        if (spot.Routes.Count > 0) return;

        if (spot.HasTrack)
        {
            var measured = BuildMeasuredRoute(spot);
            if (measured is not null) spot.Routes.Add(measured);
        }

        if (!Shapes.Value.TryGetValue(spot.Name, out var shapes)) return;

        var lat0 = spot.Latitude!.Value;
        var lon0 = spot.Longitude!.Value;

        foreach (var shape in shapes)
        {
            if (shape.Track.Count < 2) continue;
            var route = new HikeRoute
            {
                Id = shape.Id,
                Name = shape.Name,
                Kind = shape.Kind,
                Note = shape.Note,
                DistanceKm = shape.DistanceKm,
                AscentM = shape.AscentM,
                Hours = shape.Hours,
                Level = shape.Level,
                StartAlt = shape.StartAlt,
                EndAlt = shape.EndAlt,
                HighAlt = shape.HighAlt,
                IsMeasured = false
            };

            var n = shape.Track.Count;
            for (var i = 0; i < n; i++)
            {
                var p = shape.Track[i];
                if (p.Count < 2) continue;
                route.Waypoints.Add(new RouteWaypoint
                {
                    Latitude = lat0 + (p.Count > 2 ? p[1] : 0),
                    Longitude = lon0 + p[0],
                    Elevation = p.Count > 2 ? p[2] : 0,
                    DistanceKm = shape.DistanceKm * i / Math.Max(1, n - 1),
                    Kind = "track"
                });
            }

            foreach (var mark in shape.Marks)
            {
                var index = Math.Clamp(mark.I, 0, route.Waypoints.Count - 1);
                var waypoint = route.Waypoints[index];
                waypoint.Name = mark.Name;
                waypoint.Kind = mark.Kind;
                waypoint.DistanceKm = mark.DistKm;
            }

            if (route.Waypoints.Count > 1) spot.Routes.Add(route);
        }
    }

    /// <summary>把导入的 TrackPoints 变成一条实测路线（最多采样 400 点，避免界面卡顿）。</summary>
    private static HikeRoute? BuildMeasuredRoute(HikeSpot spot)
    {
        var source = spot.TrackPoints;
        if (source.Count < 2) return null;

        var step = Math.Max(1, (int)Math.Ceiling(source.Count / 400.0));
        var picked = source.Where((_, i) => i % step == 0 || i == source.Count - 1).ToList();

        var route = new HikeRoute
        {
            Id = "measured",
            Name = "实测 GPS 轨迹",
            Kind = "实测",
            Note = "来自你导入的 GPX / 在线轨迹，按原始记录点绘制；这是本工具里唯一可导航级别的轨迹。",
            Level = spot.Level,
            Hours = spot.Hours,
            IsMeasured = true
        };

        double distance = 0, ascent = 0;
        for (var i = 0; i < picked.Count; i++)
        {
            var p = picked[i];
            if (i > 0)
            {
                var prev = picked[i - 1];
                distance += HaversineKm(prev.Latitude, prev.Longitude, p.Latitude, p.Longitude);
                var rise = (p.Elevation ?? 0) - (prev.Elevation ?? 0);
                if (rise > 0) ascent += rise;
            }
            route.Waypoints.Add(new RouteWaypoint
            {
                Latitude = p.Latitude,
                Longitude = p.Longitude,
                Elevation = p.Elevation ?? 0,
                DistanceKm = distance,
                Kind = "track"
            });
        }

        route.DistanceKm = distance > 0 ? distance : spot.DistanceKm ?? 0;
        route.AscentM = ascent > 0 ? ascent : spot.Elevation ?? 0;
        route.StartAlt = picked[0].Elevation ?? 0;
        route.EndAlt = picked[^1].Elevation ?? 0;
        route.HighAlt = picked.Max(p => p.Elevation ?? 0);

        var wps = route.Waypoints;
        if (wps.Count > 0)
        {
            wps[0].Name = "轨迹起点";
            wps[0].Kind = "start";
            wps[^1].Name = "轨迹终点";
            wps[^1].Kind = "end";
            if (wps.Count > 8)
            {
                var mid = wps[wps.Count / 2];
                mid.Name = "轨迹中点";
                mid.Kind = "view";
            }
        }
        return route;
    }

    private static double HaversineKm(double lat1, double lon1, double lat2, double lon2)
    {
        const double r = 6371.0;
        var dLat = (lat2 - lat1) * Math.PI / 180;
        var dLon = (lon2 - lon1) * Math.PI / 180;
        var a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2) +
                Math.Cos(lat1 * Math.PI / 180) * Math.Cos(lat2 * Math.PI / 180) *
                Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
        return 2 * r * Math.Asin(Math.Min(1, Math.Sqrt(a)));
    }

    private static Dictionary<string, List<RouteShape>> Load()
    {
        try
        {
            string? json = null;
            var external = Path.Combine(AppContext.BaseDirectory, "Data", "routes.json");
            if (File.Exists(external))
                json = File.ReadAllText(external, Encoding.UTF8);
            else
            {
                using var stream = typeof(RouteCatalog).Assembly.GetManifestResourceStream(ResourceName);
                if (stream is not null)
                {
                    using var reader = new StreamReader(stream, Encoding.UTF8);
                    json = reader.ReadToEnd();
                }
            }

            if (string.IsNullOrWhiteSpace(json)) return new(StringComparer.Ordinal);
            var file = JsonSerializer.Deserialize<RouteCatalogFile>(json, Options);
            if (file is null) return new(StringComparer.Ordinal);
            if (!string.IsNullOrWhiteSpace(file.Notice)) Notice = file.Notice;
            return new Dictionary<string, List<RouteShape>>(file.Routes, StringComparer.Ordinal);
        }
        catch (Exception)
        {
            return new Dictionary<string, List<RouteShape>>(StringComparer.Ordinal);
        }
    }
}
