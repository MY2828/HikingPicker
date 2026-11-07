using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using HikingPicker.BLL;
using HikingPicker.DAL;
using HikingPicker.Desktop.Services;
using HikingPicker.Desktop.ViewModels;
using HikingPicker.Models;

namespace HikingPicker.Desktop.Views;

public partial class MainWindow : Window
{
    private MainWindowViewModel? _vm;

    public MainWindow()
    {
        // 无边框窗口保持不透明：兼容性最好（远程桌面 / 虚拟显示器 / 截图链路都稳定）。
        InitializeComponent();
        LoadWindowIcon();

        IHikeRepository repository = new JsonHikeRepository();
        IOnlineHikeProvider onlineProvider = new OverpassHikeProvider();
        var session = new UserSession(new JsonUserStore());
        var service = new HikeService(repository, new UserScopedStarStore(session));
        var online = new OnlineHikeService(repository, onlineProvider);
        var dialog = new FileDialogService(this);
        // 主窗口封面与图集窗口共用一个图片库实例：缓存、联网开关、状态保持一致。
        IPhotoLibrary photoLibrary = new PhotoLibrary { OnlineEnabled = !App.DisablePhotoOnline };

        var vm = new MainWindowViewModel(
            repository, service, new ClipboardService(this), dialog, online, session, this, photoLibrary);
        _vm = vm;
        DataContext = vm;

        PhotoWindow? photoWindow = null;
        vm.PhotoGalleryRequested += spot =>
        {
            if (photoWindow is not null && photoWindow.IsVisible)
            {
                photoWindow.SwitchTo(spot);
                return;
            }
            photoWindow = new PhotoWindow(spot, photoLibrary, dialog);
            photoWindow.Closed += (_, _) => photoWindow = null;
            photoWindow.Show(this);
        };

        vm.FocusMapRequested += spot =>
        {
            if (spot is not null) MapView.FocusOn(spot);
        };
        vm.RouteFitRequested += () => MapView.FitRoute();
        MapView.SpotClicked += spot => vm.SelectSpot(spot);

        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainWindowViewModel.SelectedSpot) && DetailScroll is not null)
                DetailScroll.Offset = new Vector(0, 0);
            if (e.PropertyName == nameof(MainWindowViewModel.IsLoginVisible))
                UpdateWindowStateVisuals();
        };

        Loaded += (_, _) => vm.StartOnlineRefresh();
        Closing += (_, _) => vm.SavePreference();
        UpdateWindowStateVisuals();

        // 界面校验用的启动参数：直接进主界面并预选一条线路
        if (App.AutoGuest)
        {
            vm.AutoLoginGuest();
            // --name= 可指定预选景区，便于核对某一条线路的图片与详情
            HikeSpot? Pick() => string.IsNullOrWhiteSpace(App.DebugPick) ? null :
                vm.MapSpots.FirstOrDefault(s => s.Name.Contains(App.DebugPick)) ??
                vm.Results.FirstOrDefault(c => c.Spot.Name.Contains(App.DebugPick))?.Spot;

            if (App.DebugView == "scenic")
            {
                // 界面校验：直接打开一条带真实沿途地名的风景路线地图。
                var sample = vm.MapSpots.FirstOrDefault(s => s.IsScenicRoute && s.Name.Contains("武功山"))
                             ?? vm.MapSpots.FirstOrDefault(s => s.IsScenicRoute);
                if (sample is not null) { vm.SelectSpot(sample); vm.ViewRouteOnMap(); }
            }
            else if (App.DebugView is "map" or "detail" or "records" or "hover" && vm.Results.Count > 2)
            {
                vm.SelectSpot(Pick() ?? vm.Results[0].Spot);
                if (App.DebugView == "map") vm.ViewRouteOnMap();
                else if (App.DebugView == "hover")
                {
                    // 强制窗口按钮进入 pointerover 伪类，便于截图核对按钮配色
                    ((IPseudoClasses)MaxButton.Classes).Add(":pointerover");
                    ((IPseudoClasses)CloseButton.Classes).Add(":pointerover");
                    // 在线刷新会重建列表，等 Loaded 之后再补上悬停态
                    Loaded += (_, _) => Dispatcher.UIThread.Post(
                        () => { if (vm.Results.Count > 1) vm.Results[1].SetHovered(true); },
                        DispatcherPriority.Background);
                }
                else if (App.DebugView == "records")
                {
                    vm.SelectSpot(vm.Results[1].Spot);
                    vm.SelectSpot(vm.Results[2].Spot);
                    vm.SideTabIndex = 2;
                }
            }
            else if (App.DebugView == "photos" && vm.Results.Count > 0)
            {
                // 界面校验：等主窗口真正显示后再打开图集，Show(owner) 要求 owner 已可见。
                var photoSpot = Pick() ?? vm.MapSpots.FirstOrDefault(s => s.Name.Contains("翠微峰"))
                                ?? vm.Results[0].Spot;
                Loaded += (_, _) => Dispatcher.UIThread.Post(() =>
                {
                    vm.SelectSpot(photoSpot);
                    vm.OpenPhotosCommand.Execute(null);
                }, DispatcherPriority.Background);
            }
        }
    }

    private void LoadWindowIcon()
    {
        try
        {
            var path = Path.Combine(AppContext.BaseDirectory, "Assets", "app.ico");
            if (!File.Exists(path)) return;
            using var stream = File.OpenRead(path);
            Icon = new WindowIcon(stream);
        }
        catch (Exception)
        {
            // 图标缺失不影响主功能；exe 本身还带有 ApplicationIcon。
        }
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == WindowStateProperty) UpdateWindowStateVisuals();
    }

    private void UpdateWindowStateVisuals()
    {
        var maximized = WindowState == WindowState.Maximized;
        var margin = new Thickness(maximized ? 0 : 1);
        Shell.Margin = margin;
        Shell.BorderThickness = new Thickness(maximized ? 0 : 1);
        LoginShell.Margin = margin;
        MaxButton.Content = maximized ? "❐" : "□";
    }

    // ---------- 自绘标题栏行为 ----------

    private void TitleBar_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (IsInsideInteractive(e.Source)) return;
        if (e.ClickCount == 2) { ToggleMaximize(); return; }
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) BeginMoveDrag(e);
    }

    private static bool IsInsideInteractive(object? source) =>
        source is Visual visual &&
        (visual is Button || visual.FindAncestorOfType<Button>() is not null);

    private void Minimize_Click(object? sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void Maximize_Click(object? sender, RoutedEventArgs e) => ToggleMaximize();

    private void Close_Click(object? sender, RoutedEventArgs e) => Close();

    private void ToggleMaximize() =>
        WindowState = WindowState == WindowState.Maximized
            ? WindowState.Normal
            : WindowState.Maximized;

    private void Resize_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (_vm?.IsShellInteractive != true) return;
        BeginResizeDrag(WindowEdge.SouthEast, e);
        e.Handled = true;
    }

    // ---------- 地图工具条 ----------

    private void MapFit_Click(object? sender, RoutedEventArgs e) => MapView.FitAll();

    private void MapFitRoute_Click(object? sender, RoutedEventArgs e) => MapView.FitRoute();

    private void MapZoomIn_Click(object? sender, RoutedEventArgs e) => MapView.ZoomBy(1.3);

    private void MapZoomOut_Click(object? sender, RoutedEventArgs e) => MapView.ZoomBy(0.77);
}
