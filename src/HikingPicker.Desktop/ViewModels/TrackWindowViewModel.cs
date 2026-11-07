using System.Windows.Input;
using HikingPicker.BLL;
using HikingPicker.DAL;
using HikingPicker.Models;

namespace HikingPicker.Desktop.ViewModels;

/// <summary>独立大地图窗口：软件内自绘完整轨迹，不打开任何浏览器。</summary>
public sealed class TrackWindowViewModel : ViewModelBase
{
    private readonly IFileDialogService _dialog;
    private string _statusText = string.Empty;

    public TrackWindowViewModel(
        HikeSpot spot,
        HikeRoute? route,
        IEnumerable<HikeSpot> nearby,
        IFileDialogService dialog)
    {
        Spot = spot;
        Route = route ?? spot.DefaultRoute;
        _dialog = dialog;
        MapSpots = nearby.Where(s => s.HasCoordinate)
            .Concat(new[] { spot }.Where(s => s.HasCoordinate))
            .GroupBy(s => s.Name, StringComparer.Ordinal)
            .Select(g => g.First())
            .ToList();
        ExportGpxCommand = new RelayCommand(_ => ExportGpx());
        FitRouteCommand = new RelayCommand(_ => FitRequested?.Invoke());
    }

    public event Action? FitRequested;

    public HikeSpot Spot { get; }
    public HikeRoute? Route { get; }
    public IReadOnlyList<HikeSpot> MapSpots { get; }
    public ICommand ExportGpxCommand { get; }
    public ICommand FitRouteCommand { get; }

    public string TitleText => "轨迹地图 · " + Spot.Name;

    public string InfoText => Route is null
        ? $"{Spot.LocationText}　·　{Spot.LevelText}　·　{Spot.ElevationText}　·　周边 {MapSpots.Count} 个点位"
        : $"{Spot.LocationText}　·　{Route.Name}　·　{Route.MetaText}　·　{Route.BadgeText}";

    public string HintText => Route is null
        ? "这条线路暂无可选路线。滚轮缩放、按住拖动平移；图中不含底图与行政边界。"
        : Route.IsMeasured
            ? "蓝线为导入的实测 GPS 轨迹，绿点起点 / 红点终点 / 白圈路标，橙色卡片为海拔剖面。"
            : "橙线为示意线路走向（非实测轨迹，不可导航），绿点起点 / 红点终点 / 白圈路标；导入 GPX 可查看真实轨迹。";

    public string DetailText =>
        $"{Spot.Description}\n看点：{string.Join(" · ", Spot.Tags)}\n" +
        $"导航：{Spot.NavPoint}\n{Spot.CoordinateKindText}" +
        (Route is null ? string.Empty : $"\n沿途：{string.Join(" → ", Route.NamedWaypoints.Select(w => w.Name))}");

    public string StatusText
    {
        get => _statusText;
        private set => SetField(ref _statusText, value);
    }

    private async void ExportGpx()
    {
        if (!Spot.HasTrack)
        {
            StatusText = "没有实测轨迹点可导出；示意走向不作为轨迹导出";
            return;
        }

        var safe = string.Concat(Spot.Name.Select(ch =>
            Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch));
        try
        {
            var path = await _dialog.PickSavePathAsync(safe + ".gpx");
            if (string.IsNullOrWhiteSpace(path)) return;
            HikeImportExport.ToGpx(path, Spot);
            StatusText = "已导出 GPX：" + path;
        }
        catch (Exception ex)
        {
            StatusText = "导出失败：" + ex.Message;
        }
    }
}
