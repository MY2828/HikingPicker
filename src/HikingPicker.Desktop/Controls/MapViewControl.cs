using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using HikingPicker.Models;

namespace HikingPicker.Desktop.Controls;

/// <summary>
/// 软件内嵌的「登山轨迹地图」控件（两步路风格的自绘线路视图）。
///
/// 合规说明：只用经纬度把点位与轨迹画在自绘网格上，不加载任何第三方底图瓦片，
/// 不绘制国界、省界、海岸线，不含任何地图服务 key，完全离线可用。
/// 轨迹为相对形态生成的「示意走向」或用户导入的实测 GPX，界面会明确标注性质。
/// </summary>
public sealed class MapViewControl : Control
{
    public static readonly StyledProperty<IReadOnlyList<HikeSpot>> SpotsProperty =
        AvaloniaProperty.Register<MapViewControl, IReadOnlyList<HikeSpot>>(
            nameof(Spots), Array.Empty<HikeSpot>());

    public static readonly StyledProperty<HikeSpot?> SelectedSpotProperty =
        AvaloniaProperty.Register<MapViewControl, HikeSpot?>(nameof(SelectedSpot));

    public static readonly StyledProperty<HikeRoute?> RouteProperty =
        AvaloniaProperty.Register<MapViewControl, HikeRoute?>(nameof(Route));

    public static readonly StyledProperty<bool> ShowProfileProperty =
        AvaloniaProperty.Register<MapViewControl, bool>(nameof(ShowProfile), true);

    private static readonly IBrush CanvasBrush = new SolidColorBrush(Color.Parse("#EEF5F1"));
    private static readonly IPen GridPen = new Pen(new SolidColorBrush(Color.Parse("#DCEAE2")), 1);
    private static readonly IPen AxisPen = new Pen(new SolidColorBrush(Color.Parse("#C9DED2")), 1);
    private static readonly IBrush ExactBrush = new SolidColorBrush(Color.Parse("#67A98F"));
    private static readonly IBrush ApproxBrush = new SolidColorBrush(Color.Parse("#A9C9BA"));
    private static readonly IBrush SelectedBrush = new SolidColorBrush(Color.Parse("#D85A30"));
    private static readonly IBrush HoverBrush = new SolidColorBrush(Color.Parse("#B87517"));
    private static readonly IBrush LabelBrush = new SolidColorBrush(Color.Parse("#FFFFFF"));
    private static readonly IBrush LabelTextBrush = new SolidColorBrush(Color.Parse("#22302B"));
    private static readonly IBrush InkBrush = new SolidColorBrush(Color.Parse("#5A6B63"));
    private static readonly IBrush MutedInkBrush = new SolidColorBrush(Color.Parse("#7C8D85"));

    // 轨迹配色：白色描边 + 橙色主线，接近户外轨迹 App 的视觉习惯
    private static readonly IPen RouteHaloPen = new Pen(Brushes.White, 8, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
    private static readonly IPen RouteGlowPen = new Pen(new SolidColorBrush(Color.Parse("#FDBA8C")), 6, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
    private static readonly IPen RoutePen = new Pen(new SolidColorBrush(Color.Parse("#F26522")), 3.2, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
    private static readonly IPen MeasuredRoutePen = new Pen(new SolidColorBrush(Color.Parse("#1677C8")), 3.2, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
    // 沿线方向箭头只是走势提示，刻意做淡；真正带地名的是三角地点钉。
    private static readonly IBrush ArrowBrush = new SolidColorBrush(Color.Parse("#66C44A12"));
    private static readonly IBrush StartBrush = new SolidColorBrush(Color.Parse("#12996B"));
    private static readonly IBrush EndBrush = new SolidColorBrush(Color.Parse("#D8452C"));
    private static readonly IBrush MarkBrush = new SolidColorBrush(Color.Parse("#FFFFFF"));
    private static readonly IBrush ViewBrush = new SolidColorBrush(Color.Parse("#2C7FC1"));
    // 普通地点钉用深绿，和橙色轨迹拉开对比；否则小三角会被轨迹描边吞掉。
    private static readonly IBrush WaypointBrush = new SolidColorBrush(Color.Parse("#0F6E56"));
    private static readonly IBrush PanelBrush = new SolidColorBrush(Color.Parse("#F2FFFFFF"));
    private static readonly IBrush HoverLabelBrush = new SolidColorBrush(Color.Parse("#FFF8E6"));
    private static readonly IBrush MarkHaloBrush = new SolidColorBrush(Color.Parse("#F0FFFFFF"));
    private static readonly IBrush MarkShadowBrush = new SolidColorBrush(Color.Parse("#661B3A2C"));
    private static readonly IPen PanelBorderPen = new Pen(new SolidColorBrush(Color.Parse("#D7E6DD")), 1);
    private static readonly IPen LeaderPen = new Pen(new SolidColorBrush(Color.Parse("#889AA79A")), 1);

    private readonly List<(Point Pos, HikeSpot Spot)> _hits = new();
    private readonly List<(Point Pos, RouteWaypoint Mark)> _markHits = new();
    private readonly List<Rect> _labelRects = new();

    /// <summary>信息卡 / 剖面 / 图例 / 比例尺 / 指北针占据的区域：标签一律不许落进去（它们后画会盖住标签）。</summary>
    private readonly List<Rect> _panelRects = new();
    private double _centerLat = 30;
    private double _centerLon = 105;
    private double _pixelsPerDegree = 8;
    private bool _fitted;
    private HikeSpot? _hovered;
    private RouteWaypoint? _hoveredMark;
    private Point? _dragOrigin;
    private double _dragLat;
    private double _dragLon;

    public IReadOnlyList<HikeSpot> Spots
    {
        get => GetValue(SpotsProperty);
        set => SetValue(SpotsProperty, value ?? Array.Empty<HikeSpot>());
    }

    public HikeSpot? SelectedSpot
    {
        get => GetValue(SelectedSpotProperty);
        set => SetValue(SelectedSpotProperty, value);
    }

    /// <summary>当前绘制的登山路线；为空时退回「全部点位」视图。</summary>
    public HikeRoute? Route
    {
        get => GetValue(RouteProperty);
        set => SetValue(RouteProperty, value);
    }

    public bool ShowProfile
    {
        get => GetValue(ShowProfileProperty);
        set => SetValue(ShowProfileProperty, value);
    }

    public event Action<HikeSpot>? SpotClicked;

    public int RenderedPointCount => Spots.Count(s => s.HasCoordinate);
    public int RenderedTrackPointCount => SelectedSpot?.TrackPoints.Count ?? 0;
    public int RenderedRoutePointCount => Route?.Waypoints.Count ?? 0;
    public int RenderedWaypointCount => Route?.NamedWaypoints.Count() ?? 0;
    public int RenderedProfilePointCount => ShowProfile ? (Route?.Waypoints.Count ?? 0) : 0;

    /// <summary>本帧实际画出的地点标签数，用于自检确认「每个三角标记都有地名」。</summary>
    public int RenderedLabelCount { get; private set; }

    public string ScaleText
    {
        get
        {
            var km = 100 / Math.Max(_pixelsPerDegree, 0.001) * 111;
            return km >= 1 ? $"{km:0.#} km" : $"{km * 1000:0} m";
        }
    }

    public string ViewInfoText =>
        $"中心 {_centerLat:0.000}°N / {_centerLon:0.000}°E　·　{ScaleText}/100px　·　" +
        $"轨迹 {RenderedRoutePointCount} 点 / 路标 {RenderedWaypointCount} 个 / 点位 {RenderedPointCount} 个";

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SpotsProperty || change.Property == RouteProperty)
        {
            _fitted = false;
            _hovered = null;
            _hoveredMark = null;
            InvalidateVisual();
        }
        else if (change.Property == SelectedSpotProperty || change.Property == BoundsProperty ||
                 change.Property == ShowProfileProperty)
        {
            InvalidateVisual();
        }
    }

    /// <summary>把当前路线的整条折线装进视野。</summary>
    public void FitRoute()
    {
        var points = Route?.Waypoints;
        if (points is null || points.Count < 2) { FitAll(); return; }

        var w = Math.Max(Bounds.Width, 320);
        var h = Math.Max(Bounds.Height, 240);
        var minLat = points.Min(p => p.Latitude);
        var maxLat = points.Max(p => p.Latitude);
        var minLon = points.Min(p => p.Longitude);
        var maxLon = points.Max(p => p.Longitude);
        _centerLat = (minLat + maxLat) / 2;
        _centerLon = (minLon + maxLon) / 2;

        const double pad = 74;
        var latSpan = Math.Max(maxLat - minLat, 0.004);
        var lonSpan = Math.Max(maxLon - minLon, 0.004);
        var cos = Math.Max(Math.Cos(_centerLat * Math.PI / 180), 0.25);
        var kx = (w - pad * 2) / (lonSpan * cos);
        var ky = (h - pad * 2) / latSpan;
        _pixelsPerDegree = Math.Clamp(Math.Min(kx, ky), 0.6, 500000);
        _fitted = true;
    }

    /// <summary>把全部点位装进视野。控件尺寸为 0 时（自检）也能安全执行。</summary>
    public void FitAll()
    {
        var points = Spots.Where(s => s.HasCoordinate).ToList();
        var w = Math.Max(Bounds.Width, 320);
        var h = Math.Max(Bounds.Height, 240);
        if (points.Count == 0)
        {
            _centerLat = 30;
            _centerLon = 105;
            _pixelsPerDegree = 8;
            _fitted = true;
            return;
        }

        var minLat = points.Min(p => p.Latitude!.Value);
        var maxLat = points.Max(p => p.Latitude!.Value);
        var minLon = points.Min(p => p.Longitude!.Value);
        var maxLon = points.Max(p => p.Longitude!.Value);
        _centerLat = (minLat + maxLat) / 2;
        _centerLon = (minLon + maxLon) / 2;

        const double pad = 48;
        var latSpan = Math.Max(maxLat - minLat, 0.35);
        var lonSpan = Math.Max(maxLon - minLon, 0.35);
        var cos = Math.Max(Math.Cos(_centerLat * Math.PI / 180), 0.25);
        var kx = (w - pad * 2) / (lonSpan * cos);
        var ky = (h - pad * 2) / latSpan;
        _pixelsPerDegree = Math.Clamp(Math.Min(kx, ky), 0.6, 500000);
        _fitted = true;
    }

    public void FocusOn(HikeSpot spot)
    {
        if (!spot.HasCoordinate) return;
        _centerLat = spot.Latitude!.Value;
        _centerLon = spot.Longitude!.Value;
        _pixelsPerDegree = Math.Clamp(Math.Max(_pixelsPerDegree, 90), 0.6, 500000);
        _fitted = true;
        InvalidateVisual();
    }

    public void ZoomBy(double factor)
    {
        _pixelsPerDegree = Math.Clamp(_pixelsPerDegree * factor, 0.6, 500000);
        InvalidateVisual();
    }

    private Point Project(double lat, double lon)
    {
        var cos = Math.Max(Math.Cos(_centerLat * Math.PI / 180), 0.25);
        return new Point(
            Bounds.Width / 2 + (lon - _centerLon) * cos * _pixelsPerDegree,
            Bounds.Height / 2 - (lat - _centerLat) * _pixelsPerDegree);
    }

    private static FormattedText MakeText(string text, double size = 11, IBrush? brush = null, bool bold = false) =>
        new(text, CultureInfo.GetCultureInfo("zh-CN"), FlowDirection.LeftToRight,
            new Typeface(FontFamily.Default, bold ? FontStyle.Normal : FontStyle.Normal,
                bold ? FontWeight.SemiBold : FontWeight.Normal),
            size, brush ?? InkBrush);

    public override void Render(DrawingContext context)
    {
        var w = Bounds.Width;
        var h = Bounds.Height;
        if (w <= 0 || h <= 0) return;
        if (!_fitted)
        {
            if (Route is { Waypoints.Count: > 1 }) FitRoute();
            else FitAll();
        }

        context.FillRectangle(CanvasBrush, new Rect(0, 0, w, h));
        _hits.Clear();
        _markHits.Clear();

        DrawGrid(context, w, h);
        DrawSpotLayer(context, w, h);
        DrawRouteLine(context);
        DrawRouteMarks(context, w, h);
        DrawInfoCard(context, w);
        if (ShowProfile) DrawElevationProfile(context, w, h);
        DrawScaleBar(context, h);
        DrawCompass(context, w);
        DrawLegend(context, w, h);
    }

    private void DrawGrid(DrawingContext context, double w, double h)
    {
        var step = NiceStep(80 / Math.Max(_pixelsPerDegree, 0.001));
        var cos = Math.Max(Math.Cos(_centerLat * Math.PI / 180), 0.25);
        var latHalf = h / 2 / _pixelsPerDegree;
        var lonHalf = w / 2 / (_pixelsPerDegree * cos);

        var latStart = Math.Floor((_centerLat - latHalf) / step) * step;
        for (var lat = latStart; lat <= _centerLat + latHalf + step; lat += step)
        {
            var y = Project(lat, _centerLon).Y;
            if (y < 0 || y > h) continue;
            context.DrawLine(AxisPen, new Point(0, y), new Point(w, y));
            context.DrawText(MakeText($"{lat:0.###}°N", 10, MutedInkBrush), new Point(6, y + 3));
        }

        var lonStart = Math.Floor((_centerLon - lonHalf) / step) * step;
        for (var lon = lonStart; lon <= _centerLon + lonHalf + step; lon += step)
        {
            var x = Project(_centerLat, lon).X;
            if (x < 0 || x > w) continue;
            context.DrawLine(GridPen, new Point(x, 0), new Point(x, h));
            context.DrawText(MakeText($"{lon:0.###}°E", 10, MutedInkBrush), new Point(x + 4, 6));
        }
    }

    private static double NiceStep(double raw)
    {
        double[] steps = { 0.0005, 0.001, 0.002, 0.005, 0.01, 0.02, 0.05, 0.1, 0.2, 0.5, 1, 2, 5, 10, 20, 30 };
        return steps.FirstOrDefault(s => s >= raw, 30);
    }

    private void DrawSpotLayer(DrawingContext context, double w, double h)
    {
        foreach (var spot in Spots)
        {
            if (!spot.HasCoordinate) continue;
            var p = Project(spot.Latitude!.Value, spot.Longitude!.Value);
            if (p.X < -20 || p.X > w + 20 || p.Y < -20 || p.Y > h + 20) continue;

            var isSelected = SelectedSpot is not null && SelectedSpot.Name == spot.Name;
            var isHovered = ReferenceEquals(_hovered, spot);
            var radius = isSelected ? 6 : isHovered ? 5.5 : 3;
            var brush = isSelected ? SelectedBrush : isHovered ? HoverBrush :
                spot.IsApproximateLocation ? ApproxBrush : ExactBrush;

            if (isSelected)
                context.DrawEllipse(new SolidColorBrush(Color.Parse("#FBE3D6")), null, p, 11, 11);
            context.DrawEllipse(brush, isSelected ? new Pen(Brushes.White, 1.4) : null, p, radius, radius);
            _hits.Add((p, spot));
        }

        if (Route is not null) return;
        var labelTarget = _hovered ?? SelectedSpot;
        if (labelTarget is not null)
        {
            var hit = _hits.FirstOrDefault(x => x.Spot.Name == labelTarget.Name);
            if (hit.Spot is not null) DrawLabel(context, hit.Pos, labelTarget.Name, w);
        }
    }

    private void DrawRouteLine(DrawingContext context)
    {
        var points = Route?.Waypoints;
        if (points is null || points.Count < 2) return;

        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            ctx.BeginFigure(Project(points[0].Latitude, points[0].Longitude), false);
            for (var i = 1; i < points.Count; i++)
                ctx.LineTo(Project(points[i].Latitude, points[i].Longitude));
            ctx.EndFigure(false);
        }

        // 三层描边：白色外圈 → 浅橙光晕 → 实色主线
        context.DrawGeometry(null, RouteHaloPen, geometry);
        context.DrawGeometry(null, RouteGlowPen, geometry);
        context.DrawGeometry(null, Route?.IsMeasured == true ? MeasuredRoutePen : RoutePen, geometry);

        // 沿线方向箭头
        var stride = Math.Max(8, points.Count / 9);
        for (var i = stride; i < points.Count - 1; i += stride)
        {
            var a = Project(points[i - 1].Latitude, points[i - 1].Longitude);
            var b = Project(points[i].Latitude, points[i].Longitude);
            var dx = b.X - a.X;
            var dy = b.Y - a.Y;
            var len = Math.Sqrt(dx * dx + dy * dy);
            if (len < 6) continue;
            dx /= len; dy /= len;
            var cx = b.X; var cy = b.Y;
            const double size = 4;
            var tri = new StreamGeometry();
            using (var tc = tri.Open())
            {
                tc.BeginFigure(new Point(cx + dx * size, cy + dy * size), true);
                tc.LineTo(new Point(cx - dx * size * 0.6 - dy * size * 0.7, cy - dy * size * 0.6 + dx * size * 0.7));
                tc.LineTo(new Point(cx - dx * size * 0.6 + dy * size * 0.7, cy - dy * size * 0.6 - dx * size * 0.7));
                tc.EndFigure(true);
            }
            context.DrawGeometry(ArrowBrush, null, tri);
        }
    }

    /// <summary>
    /// 每个路标都画一个指向坐标点的三角地点钉，并且【全部】常显地名标签。
    /// 标签按起终点优先的顺序做重叠避让，实在挤不下时用引线拉到旁边，
    /// 不会再出现「只有起终点有字、其余要 hover 才展开」的情况。
    /// </summary>
    private void DrawRouteMarks(DrawingContext context, double w, double h)
    {
        _labelRects.Clear();
        _panelRects.Clear();
        RenderedLabelCount = 0;
        var route = Route;
        if (route is null) return;

        // 信息卡 / 剖面 / 图例 / 比例尺 / 指北针先占住位置，标签不压在这些元素上。
        void Reserve(Rect r) { _labelRects.Add(r); _panelRects.Add(r); }
        Reserve(new Rect(14, 14, Math.Min(w - 28, 500), 88));
        Reserve(new Rect(0, h - 32, w, 28));
        Reserve(new Rect(8, h - 72, 132, 44));
        Reserve(new Rect(w - 58, 20, 52, 56));
        if (ShowProfile && w >= 380 && h >= 260)
        {
            var pw = Math.Clamp(w * 0.36, 190, 300);
            Reserve(new Rect(w - pw - 14, h - 118, pw, 104));
        }

        var visible = new List<(Point Pos, RouteWaypoint Mark)>();
        foreach (var mark in route.NamedWaypoints)
        {
            var p = Project(mark.Latitude, mark.Longitude);
            if (p.X < -30 || p.X > w + 30 || p.Y < -30 || p.Y > h + 30) continue;
            visible.Add((p, mark));
            _markHits.Add((p, mark));
            DrawTriangleMark(context, p, mark);
        }

        foreach (var (p, mark) in visible
                     .OrderBy(x => MarkPriority(x.Mark.Kind))
                     .ThenBy(x => x.Mark.DistanceKm))
            DrawWaypointLabel(context, p, mark, w, h);
    }

    private static int MarkPriority(string kind) => kind switch
    {
        "start" => 0, "end" => 1, "view" => 2, _ => 3
    };

    /// <summary>倒三角：尖端正好落在坐标点上，比圆点更像「地点标记」。</summary>
    private void DrawTriangleMark(DrawingContext context, Point p, RouteWaypoint mark)
    {
        var isStart = mark.Kind == "start";
        var isEnd = mark.Kind == "end";
        var isView = mark.Kind == "view";
        var isHover = ReferenceEquals(_hoveredMark, mark);
        var color = isStart ? StartBrush : isEnd ? EndBrush : isView ? ViewBrush : WaypointBrush;
        var size = (isStart || isEnd ? 15.0 : 13.0) * (isHover ? 1.2 : 1.0);

        // 阴影 + 窄白环 + 大面积实色三角：白环只留 1.5px 左右，避免把实色挤成细边、远看发白。
        context.DrawGeometry(MarkShadowBrush, null, TriangleGeometry(new Point(p.X + 1.5, p.Y + 2.5), size + 3));
        context.DrawGeometry(MarkHaloBrush, null, TriangleGeometry(p, size + 1.6));
        context.DrawGeometry(color, new Pen(MarkBrush, isHover ? 1.8 : 1.3), TriangleGeometry(p, size));
        context.DrawEllipse(MarkBrush, null, new Point(p.X, p.Y - size * 0.55), 1.8, 1.8);
    }

    private static StreamGeometry TriangleGeometry(Point p, double size)
    {
        var geometry = new StreamGeometry();
        using (var g = geometry.Open())
        {
            // 第二个参数必须为 true（isFilled），否则 DrawGeometry 的填充画刷完全不生效、只剩描边
            g.BeginFigure(new Point(p.X - size * 0.82, p.Y - size), true);
            g.LineTo(new Point(p.X + size * 0.82, p.Y - size));
            g.LineTo(new Point(p.X, p.Y));
            g.EndFigure(true);
        }
        return geometry;
    }

    private void DrawWaypointLabel(DrawingContext context, Point p, RouteWaypoint mark, double w, double h)
    {
        var text = MakeText(mark.Label, 10.5, LabelTextBrush, true);
        var boxW = Math.Min(text.Width + 16, Math.Max(120, w - 8));
        const double boxH = 21;
        var isHover = ReferenceEquals(_hoveredMark, mark);
        var color = mark.Kind switch
        {
            "start" => StartBrush, "end" => EndBrush, "view" => ViewBrush, _ => WaypointBrush
        };

        (double dx, double dy)[] candidates =
        {
            (14, -boxH - 12), (-boxW / 2, -boxH - 16), (14, 10),
            (-boxW - 14, -boxH - 12), (-boxW - 14, -boxH / 2), (-boxW - 14, 10),
            (-boxW / 2, 12), (18, -boxH / 2),
            (28, -boxH - 30), (-boxW - 28, -boxH - 30), (28, 26), (-boxW - 28, 26)
        };

        Rect best = default;
        var bestPenalty = double.MaxValue;
        foreach (var (dx, dy) in candidates)
        {
            var x = Math.Clamp(p.X + dx, 4, Math.Max(4, w - boxW - 4));
            var y = Math.Clamp(p.Y + dy, 4, Math.Max(4, h - boxH - 4));
            var rect = new Rect(x, y, boxW, boxH);
            // 重叠面积为主，越界被 clamp 后偏离理想位置的距离为次。
            var penalty = OverlapArea(rect)
                          + (Math.Abs(rect.X - (p.X + dx)) + Math.Abs(rect.Y - (p.Y + dy))) * 0.02;
            if (penalty < bestPenalty) { bestPenalty = penalty; best = rect; }
            if (penalty <= 0.001) break;
        }

        // 若最终落点仍压到信息卡/剖面/图例（它们后画、会盖住标签），把标签挪到该面板正上方或正下方。
        foreach (var panel in _panelRects)
        {
            if (!Intersects(best, panel)) continue;
            var above = panel.Y - boxH - 4;
            var below = panel.Bottom + 4;
            var y = above >= 4 ? above : below;
            var x = Math.Clamp(best.X, 4, Math.Max(4, w - boxW - 4));
            best = new Rect(x, Math.Clamp(y, 4, Math.Max(4, h - boxH - 4)), boxW, boxH);
        }

        _labelRects.Add(best);
        RenderedLabelCount++;

        var anchor = new Point(
            Math.Clamp(p.X, best.X + 3, best.Right - 3),
            Math.Clamp(p.Y, best.Y + 3, best.Bottom - 3));
        if (Math.Abs(anchor.X - p.X) + Math.Abs(anchor.Y - p.Y) > 5)
            context.DrawLine(LeaderPen, p, anchor);

        context.FillRectangle(isHover ? HoverLabelBrush : LabelBrush, best);
        context.DrawRectangle(null, isHover ? new Pen(color, 1.4) : PanelBorderPen, best);
        context.FillRectangle(color, new Rect(best.X, best.Y + 3, 3, boxH - 6));
        context.DrawText(text, new Point(best.X + 8, best.Y + 3));
    }

    private static bool Intersects(Rect a, Rect b) =>
        Math.Min(a.Right, b.Right) - Math.Max(a.X, b.X) > 0 &&
        Math.Min(a.Bottom, b.Bottom) - Math.Max(a.Y, b.Y) > 0;

    private double OverlapArea(Rect r)
    {
        double total = 0;
        foreach (var other in _labelRects)
        {
            var ox = Math.Max(0, Math.Min(r.Right, other.Right) - Math.Max(r.X, other.X));
            var oy = Math.Max(0, Math.Min(r.Bottom, other.Bottom) - Math.Max(r.Y, other.Y));
            total += ox * oy;
        }
        return total;
    }

    private void DrawInfoCard(DrawingContext context, double w)
    {
        var route = Route;
        var title = route?.Name ?? (SelectedSpot?.Name ?? "全部点位分布");
        var line2 = route?.MetaText ??
                    (SelectedSpot is null ? "选择一条线路查看登山路线" : SelectedSpot.LocationText + " · 请选择登山路线");
        var badge = route?.BadgeText ?? "点位视图";

        var t1 = MakeText(title, 14, LabelTextBrush, true);
        var t2 = MakeText(line2, 11, InkBrush);
        var t3 = MakeText(badge, 10, Brushes.White, true);
        var altLine = route?.AltText ?? string.Empty;
        var t4 = string.IsNullOrEmpty(altLine) ? null : MakeText(altLine, 10, MutedInkBrush);
        var boxW = Math.Max(Math.Max(t1.Width, Math.Max(t2.Width, t4?.Width ?? 0)) + t3.Width + 46, 240);
        boxW = Math.Min(boxW, Math.Max(220, w - 28));
        var boxH = t4 is null ? 66 : 82;

        context.FillRectangle(PanelBrush, new Rect(14, 14, boxW, boxH));
        context.DrawRectangle(null, PanelBorderPen, new Rect(14, 14, boxW, boxH));
        context.DrawText(t1, new Point(26, 22));
        context.DrawText(t2, new Point(26, 45));
        if (t4 is not null) context.DrawText(t4, new Point(26, 62));

        var badgeW = t3.Width + 16;
        var badgeBrush = route?.IsMeasured == true
            ? new SolidColorBrush(Color.Parse("#1677C8"))
            : route is not null
                ? new SolidColorBrush(Color.Parse("#E07A2F"))
                : new SolidColorBrush(Color.Parse("#7C8D85"));
        context.FillRectangle(badgeBrush, new Rect(14 + boxW - badgeW - 10, 20, badgeW, 20));
        context.DrawText(t3, new Point(14 + boxW - badgeW - 2, 24));
    }

    /// <summary>右下角海拔剖面：面积折线 + 最高点 / 里程刻度。</summary>
    private void DrawElevationProfile(DrawingContext context, double w, double h)
    {
        var points = Route?.Waypoints;
        if (points is null || points.Count < 2 || w < 380 || h < 260) return;

        var pw = Math.Clamp(w * 0.36, 190, 300);
        const double ph = 104;
        var x = w - pw - 14;
        var y = h - ph - 14;
        var rect = new Rect(x, y, pw, ph);

        context.FillRectangle(new SolidColorBrush(Color.Parse("#F4FFFFFF")), rect);
        context.DrawRectangle(null, PanelBorderPen, rect);

        var title = MakeText("海拔剖面（示意）", 10, MutedInkBrush, true);
        context.DrawText(title, new Point(x + 10, y + 7));

        var minEle = points.Min(p => p.Elevation);
        var maxEle = Math.Max(points.Max(p => p.Elevation), minEle + 50);
        var chartX = x + 10;
        var chartY = y + 26;
        var chartW = pw - 20;
        var chartH = ph - 48;

        for (var k = 1; k <= 2; k++)
        {
            var gy = chartY + chartH * k / 3.0;
            context.DrawLine(GridPen, new Point(chartX, gy), new Point(chartX + chartW, gy));
        }

        var area = new StreamGeometry();
        using (var g = area.Open())
        {
            g.BeginFigure(new Point(chartX, chartY + chartH), true);
            for (var i = 0; i < points.Count; i++)
            {
                var px = chartX + chartW * i / (points.Count - 1);
                var py = chartY + chartH * (1 - (points[i].Elevation - minEle) / (maxEle - minEle));
                g.LineTo(new Point(px, py));
            }
            g.LineTo(new Point(chartX + chartW, chartY + chartH));
            g.EndFigure(true);
        }
        context.DrawGeometry(new SolidColorBrush(Color.Parse("#55F26522")), null, area);

        var line = new StreamGeometry();
        using (var g = line.Open())
        {
            g.BeginFigure(new Point(chartX, chartY + chartH), false);
            for (var i = 0; i < points.Count; i++)
            {
                var px = chartX + chartW * i / (points.Count - 1);
                var py = chartY + chartH * (1 - (points[i].Elevation - minEle) / (maxEle - minEle));
                g.LineTo(new Point(px, py));
            }
            g.EndFigure(false);
        }
        context.DrawGeometry(null, new Pen(new SolidColorBrush(Color.Parse("#E2641F")), 1.8), line);

        var route = Route!;
        var altText = route.StartAlt > 0
            ? $"登山口 {route.StartAlt:0} · 最高 {route.HighAlt:0} · 终点 {route.EndAlt:0} m"
            : $"最高 {maxEle:0} m";
        context.DrawText(MakeText(altText, 9.5, InkBrush), new Point(chartX, y + ph - 16));
        var dist = MakeText($"全程 {route.DistanceKm:0.#} km", 9.5, MutedInkBrush);
        context.DrawText(dist, new Point(x + pw - dist.Width - 10, y + ph - 16));
    }

    private void DrawLabel(DrawingContext context, Point p, string name, double w)
    {
        var text = MakeText(name, 12, LabelTextBrush);
        var boxW = Math.Min(text.Width + 16, 190);
        const double boxH = 24;
        var x = Math.Clamp(p.X + 12, 4, Math.Max(4, w - boxW - 4));
        var y = Math.Max(4, p.Y - boxH - 10);
        context.FillRectangle(LabelBrush, new Rect(x, y, boxW, boxH));
        context.DrawRectangle(null, PanelBorderPen, new Rect(x, y, boxW, boxH));
        context.DrawText(text, new Point(x + 8, y + 4));
    }

    private void DrawScaleBar(DrawingContext context, double h)
    {
        const double y = 30;
        const double x = 18;
        var pen = new Pen(InkBrush, 2);
        context.DrawLine(pen, new Point(x, h - y), new Point(x + 100, h - y));
        context.DrawLine(pen, new Point(x, h - y - 4), new Point(x, h - y + 4));
        context.DrawLine(pen, new Point(x + 100, h - y - 4), new Point(x + 100, h - y + 4));
        context.DrawText(MakeText(ScaleText, 11, InkBrush, true), new Point(x, h - y - 20));
    }

    private static void DrawCompass(DrawingContext context, double w)
    {
        var cx = w - 32;
        const double cy = 44;
        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            ctx.BeginFigure(new Point(cx, cy - 14), true);
            ctx.LineTo(new Point(cx - 6, cy + 10));
            ctx.LineTo(new Point(cx, cy + 5));
            ctx.LineTo(new Point(cx + 6, cy + 10));
            ctx.EndFigure(true);
        }
        context.DrawGeometry(EndBrush, null, geometry);
        context.DrawText(MakeText("N", 11, InkBrush, true), new Point(cx - 4, cy + 12));
    }

    private void DrawLegend(DrawingContext context, double w, double h)
    {
        var text = MakeText(
            Route is null
                ? "自绘点位示意图 · 不含底图 / 行政边界 · 浅色点为城市范围示意定位"
                : Route.IsMeasured
                    ? "实测 GPS 轨迹 · ▼ 三角标记为沿途地点 · 自绘网格，不含底图与行政边界"
                    : "示意线路走向（非实测轨迹，不可导航）· ▼ 每个三角标记都标了地点 · 自绘网格不含底图",
            10, MutedInkBrush);
        var boxW = text.Width + 20;
        var x = Math.Max(8, (w - boxW) / 2);
        context.FillRectangle(new SolidColorBrush(Color.Parse("#E6F2EB")), new Rect(x, h - 28, boxW, 20));
        context.DrawText(text, new Point(x + 10, h - 24));
    }

    private HikeSpot? HitTestSpot(Point p)
    {
        HikeSpot? best = null;
        var bestDistance = 12.0;
        foreach (var (pos, spot) in _hits)
        {
            var d = Math.Sqrt((pos.X - p.X) * (pos.X - p.X) + (pos.Y - p.Y) * (pos.Y - p.Y));
            if (d < bestDistance) { bestDistance = d; best = spot; }
        }
        return best;
    }

    private RouteWaypoint? HitTestMark(Point p)
    {
        RouteWaypoint? best = null;
        var bestDistance = 14.0;
        foreach (var (pos, mark) in _markHits)
        {
            var d = Math.Sqrt((pos.X - p.X) * (pos.X - p.X) + (pos.Y - p.Y) * (pos.Y - p.Y));
            if (d < bestDistance) { bestDistance = d; best = mark; }
        }
        return best;
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        ZoomBy(e.Delta.Y > 0 ? 1.25 : 0.8);
        e.Handled = true;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        var p = e.GetPosition(this);
        var mark = HitTestMark(p);
        if (mark is not null) { e.Handled = true; return; }

        var hit = HitTestSpot(p);
        if (hit is not null)
        {
            SpotClicked?.Invoke(hit);
            e.Handled = true;
            return;
        }

        _dragOrigin = p;
        _dragLat = _centerLat;
        _dragLon = _centerLon;
        e.Pointer.Capture(this);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        var p = e.GetPosition(this);
        if (_dragOrigin is not null && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            var dx = p.X - _dragOrigin.Value.X;
            var dy = p.Y - _dragOrigin.Value.Y;
            var cos = Math.Max(Math.Cos(_dragLat * Math.PI / 180), 0.25);
            _centerLon = _dragLon - dx / (_pixelsPerDegree * cos);
            _centerLat = _dragLat + dy / _pixelsPerDegree;
            InvalidateVisual();
            return;
        }

        var mark = HitTestMark(p);
        var spot = mark is null ? HitTestSpot(p) : null;
        if (!ReferenceEquals(mark, _hoveredMark) || !ReferenceEquals(spot, _hovered))
        {
            _hoveredMark = mark;
            _hovered = spot;
            Cursor = mark is not null || spot is not null
                ? new Cursor(StandardCursorType.Hand)
                : new Cursor(StandardCursorType.Arrow);
            InvalidateVisual();
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        _dragOrigin = null;
        if (e.Pointer.Captured == this) e.Pointer.Capture(null);
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        _hovered = null;
        _hoveredMark = null;
        InvalidateVisual();
    }
}
