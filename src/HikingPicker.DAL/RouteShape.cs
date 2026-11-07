namespace HikingPicker.DAL;

/// <summary>routes.json 里的一条示意路线（相对偏移形态）。</summary>
public sealed class RouteShape
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Kind { get; set; } = string.Empty;
    public string Note { get; set; } = string.Empty;
    public double DistanceKm { get; set; }
    public double AscentM { get; set; }
    public double Hours { get; set; }
    public int Level { get; set; }

    /// <summary>登山口海拔（米）。</summary>
    public double StartAlt { get; set; }

    /// <summary>终点海拔（米）；往返/环线与起点相同，穿越为另一侧垭口。</summary>
    public double EndAlt { get; set; }

    /// <summary>路线最高点海拔（米）。</summary>
    public double HighAlt { get; set; }

    /// <summary>[dLon, dLat, elevation] 三元组；单位为度 / 米。</summary>
    public List<List<double>> Track { get; set; } = new();
    public List<RouteMarkShape> Marks { get; set; } = new();
}

public sealed class RouteMarkShape
{
    public int I { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Kind { get; set; } = string.Empty;
    public double DistKm { get; set; }
}

public sealed class RouteCatalogFile
{
    public int Version { get; set; }
    public string Notice { get; set; } = string.Empty;
    public Dictionary<string, List<RouteShape>> Routes { get; set; } = new(StringComparer.Ordinal);
}
