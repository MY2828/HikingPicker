using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using HikingPicker.Models;

namespace HikingPicker.Desktop.Controls;

/// <summary>
/// 轨迹示意图：把轨迹点按经纬度等比投影画成折线。
/// 刻意不加载底图、不画行政边界，因此完全离线可用，也不涉及地图数据源合规问题。
/// </summary>
public sealed class TrackPreviewControl : Control
{
    private static readonly IBrush BackgroundBrush = new SolidColorBrush(Color.Parse("#FBFDFC"));
    private static readonly IBrush GridBrush = new SolidColorBrush(Color.Parse("#E7ECEA"));
    private static readonly IPen GridPen = new Pen(GridBrush, 1);
    private static readonly IPen LinePen = new Pen(new SolidColorBrush(Color.Parse("#0F6E56")), 2.2, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
    private static readonly IBrush StartBrush = new SolidColorBrush(Color.Parse("#1D9E75"));
    private static readonly IBrush EndBrush = new SolidColorBrush(Color.Parse("#D85A30"));

    private IReadOnlyList<TrackPoint> _points = Array.Empty<TrackPoint>();

    public int PointCount => _points.Count;

    public void SetPoints(IEnumerable<TrackPoint> points)
    {
        _points = points?.ToList() ?? new List<TrackPoint>();
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        var w = Bounds.Width;
        var h = Bounds.Height;
        if (w <= 0 || h <= 0) return;

        context.FillRectangle(BackgroundBrush, new Rect(0, 0, w, h));
        for (var i = 1; i < 6; i++)
        {
            context.DrawLine(GridPen, new Point(w * i / 6, 0), new Point(w * i / 6, h));
            context.DrawLine(GridPen, new Point(0, h * i / 6), new Point(w, h * i / 6));
        }

        if (_points.Count < 2) return;

        var minLat = _points.Min(p => p.Latitude);
        var maxLat = _points.Max(p => p.Latitude);
        var minLon = _points.Min(p => p.Longitude);
        var maxLon = _points.Max(p => p.Longitude);

        const double pad = 28;
        var spanLon = Math.Max(maxLon - minLon, 1e-7);
        var spanLat = Math.Max(maxLat - minLat, 1e-7);
        var scale = Math.Min((w - pad * 2) / spanLon, (h - pad * 2) / spanLat);
        var offsetX = (w - spanLon * scale) / 2 - minLon * scale;
        var offsetY = (h - spanLat * scale) / 2 + maxLat * scale;

        Point Project(TrackPoint p) => new(offsetX + p.Longitude * scale, offsetY - p.Latitude * scale);

        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            ctx.BeginFigure(Project(_points[0]), false);
            for (var i = 1; i < _points.Count; i++) ctx.LineTo(Project(_points[i]));
            ctx.EndFigure(false);
        }
        context.DrawGeometry(null, LinePen, geometry);

        var first = Project(_points[0]);
        var last = Project(_points[^1]);
        context.DrawEllipse(StartBrush, null, first, 5, 5);
        context.DrawEllipse(EndBrush, null, last, 5, 5);
    }
}
