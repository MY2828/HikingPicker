using System.Globalization;
using System.Text;
using System.Xml.Linq;
using HikingPicker.Models;

namespace HikingPicker.DAL;

/// <summary>GPX / CSV 的导入导出。纯文件 IO，属于数据层。</summary>
public static class HikeImportExport
{
    private static readonly string[] Headers =
    {
        "名称", "省份", "大区", "城市", "海拔m", "耗时", "小时", "强度", "看点", "描述", "导航点", "里程km", "纬度", "经度"
    };

    public static IReadOnlyList<HikeSpot> FromGpx(string path)
    {
        var doc = XDocument.Load(path);
        var result = new List<HikeSpot>();
        var baseName = Path.GetFileNameWithoutExtension(path);

        var tracks = doc.Descendants().Where(e => e.Name.LocalName == "trk").ToList();
        if (tracks.Count == 0)
        {
            var all = ReadPoints(doc);
            if (all.Count > 0) result.Add(BuildFromPoints(baseName, all));
            return result;
        }

        foreach (var trk in tracks)
        {
            var title = trk.Elements().FirstOrDefault(e => e.Name.LocalName == "name")?.Value;
            var points = ReadPoints(trk);
            if (points.Count == 0) continue;
            result.Add(BuildFromPoints(string.IsNullOrWhiteSpace(title) ? baseName : title.Trim(), points));
        }
        return result;
    }

    public static IReadOnlyList<HikeSpot> FromCsv(string path)
    {
        var lines = File.ReadAllLines(path, Encoding.UTF8);
        if (lines.Length < 2) return Array.Empty<HikeSpot>();

        var result = new List<HikeSpot>();
        for (var i = 1; i < lines.Length; i++)
        {
            var cells = SplitCsvLine(lines[i]);
            if (cells.Count < 2 || string.IsNullOrWhiteSpace(cells[0])) continue;

            string S(int n) => n < cells.Count ? cells[n].Trim() : string.Empty;
            double? D(int n) => double.TryParse(S(n), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;
            int? I(int n) => int.TryParse(S(n), out var v) ? v : null;

            result.Add(new HikeSpot
            {
                Name = S(0),
                Province = S(1),
                Region = string.IsNullOrWhiteSpace(S(2)) ? ProvinceCatalog.RegionOf(S(1)) : S(2),
                City = S(3),
                Elevation = I(4),
                Duration = S(5),
                Hours = D(6) ?? 0,
                Level = I(7) is >= 1 and <= 4 ? I(7)!.Value : 3,
                Tags = S(8).Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList(),
                Description = S(9),
                NavPoint = S(10),
                DistanceKm = D(11),
                Latitude = D(12),
                Longitude = D(13),
                Source = "自建导入",
                IsNew = true
            });
        }
        return result;
    }

    public static void ToCsv(string path, IEnumerable<HikeSpot> spots)
    {
        var sb = new StringBuilder();
        sb.AppendLine(string.Join(",", Headers.Select(Escape)));
        foreach (var s in spots)
        {
            var row = new[]
            {
                s.Name, s.Province, s.Region, s.City,
                s.Elevation?.ToString(CultureInfo.InvariantCulture) ?? "",
                s.Duration, s.Hours.ToString("0.##", CultureInfo.InvariantCulture),
                s.Level.ToString(CultureInfo.InvariantCulture),
                string.Join("|", s.Tags), s.Description, s.NavPoint,
                s.DistanceKm?.ToString("0.##", CultureInfo.InvariantCulture) ?? "",
                s.Latitude?.ToString("0.######", CultureInfo.InvariantCulture) ?? "",
                s.Longitude?.ToString("0.######", CultureInfo.InvariantCulture) ?? ""
            };
            sb.AppendLine(string.Join(",", row.Select(Escape)));
        }
        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(true));
    }

    public static void ToGpx(string path, HikeSpot spot)
    {
        var gpx = new XElement("gpx",
            new XAttribute("version", "1.1"),
            new XAttribute("creator", "HikingPicker"),
            new XElement("metadata", new XElement("name", spot.Name)),
            new XElement("trk",
                new XElement("name", spot.Name),
                new XElement("trkseg",
                    spot.TrackPoints.Select(p =>
                        new XElement("trkpt",
                            new XAttribute("lat", p.Latitude.ToString("0.######", CultureInfo.InvariantCulture)),
                            new XAttribute("lon", p.Longitude.ToString("0.######", CultureInfo.InvariantCulture)),
                            p.Elevation.HasValue
                                ? new XElement("ele", p.Elevation.Value.ToString("0.#", CultureInfo.InvariantCulture))
                                : null)))));
        new XDocument(gpx).Save(path);
    }

    private static HikeSpot BuildFromPoints(string name, List<TrackPoint> points)
    {
        var km = 0.0;
        for (var i = 1; i < points.Count; i++) km += Haversine(points[i - 1], points[i]);
        var first = points[0];

        return new HikeSpot
        {
            Name = name,
            Province = string.Empty,
            Region = string.Empty,
            City = string.Empty,
            Area = "GPX 轨迹",
            Duration = $"约 {km:0.#}km",
            Hours = km / 4.0,
            Level = km > 20 ? 4 : km > 8 ? 3 : 2,
            Tags = new List<string> { "步道", "轨迹" },
            Description = $"从 GPX 导入，共 {points.Count} 个轨迹点，里程按坐标估算，仅供参考。",
            NavPoint = "导入的轨迹",
            DistanceKm = Math.Round(km, 1),
            Latitude = first.Latitude,
            Longitude = first.Longitude,
            TrackPoints = points,
            Source = "自建导入",
            IsNew = true
        };
    }

    private static List<TrackPoint> ReadPoints(XContainer root) =>
        root.Descendants()
            .Where(e => e.Name.LocalName is "trkpt" or "wpt" or "rtept")
            .Select(e => new
            {
                E = e,
                Lat = double.TryParse(e.Attribute("lat")?.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var la) ? la : double.NaN,
                Lon = double.TryParse(e.Attribute("lon")?.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var lo) ? lo : double.NaN,
                Ele = double.TryParse(e.Elements().FirstOrDefault(x => x.Name.LocalName == "ele")?.Value,
                    NumberStyles.Float, CultureInfo.InvariantCulture, out var el) ? el : (double?)null
            })
            .Where(x => !double.IsNaN(x.Lat) && !double.IsNaN(x.Lon))
            .Select(x => new TrackPoint { Latitude = x.Lat, Longitude = x.Lon, Elevation = x.Ele })
            .ToList();

    private static double Haversine(TrackPoint a, TrackPoint b)
    {
        const double r = 6371.0;
        var dLat = (b.Latitude - a.Latitude) * Math.PI / 180;
        var dLon = (b.Longitude - a.Longitude) * Math.PI / 180;
        var la1 = a.Latitude * Math.PI / 180;
        var la2 = b.Latitude * Math.PI / 180;
        var h = Math.Sin(dLat / 2) * Math.Sin(dLat / 2) +
                Math.Cos(la1) * Math.Cos(la2) * Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
        return 2 * r * Math.Asin(Math.Sqrt(h));
    }

    private static string Escape(string value) =>
        value.Contains(',') || value.Contains('"') || value.Contains('\n')
            ? "\"" + value.Replace("\"", "\"\"") + "\""
            : value;

    private static List<string> SplitCsvLine(string line)
    {
        var cells = new List<string>();
        var sb = new StringBuilder();
        var quoted = false;
        for (var i = 0; i < line.Length; i++)
        {
            var ch = line[i];
            if (ch == '"')
            {
                if (quoted && i + 1 < line.Length && line[i + 1] == '"') { sb.Append('"'); i++; }
                else quoted = !quoted;
            }
            else if (ch == ',' && !quoted) { cells.Add(sb.ToString()); sb.Clear(); }
            else sb.Append(ch);
        }
        cells.Add(sb.ToString());
        return cells;
    }
}
