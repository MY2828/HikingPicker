using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using HikingPicker.BLL;
using HikingPicker.Desktop.ViewModels;
using HikingPicker.Models;

namespace HikingPicker.Desktop.Views;

public partial class TrackWindow : Window
{
    public TrackWindow()
    {
        InitializeComponent();
        LoadWindowIcon();
        UpdateWindowStateVisuals();
    }

    public TrackWindow(HikeSpot spot, HikeRoute? route, IEnumerable<HikeSpot> nearby, IFileDialogService dialog) : this()
    {
        Title = "轨迹地图 · " + spot.Name;
        var vm = new TrackWindowViewModel(spot, route, nearby, dialog);
        DataContext = vm;
        vm.FitRequested += () => MapView.FitRoute();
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
        catch (Exception) { }
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == WindowStateProperty) UpdateWindowStateVisuals();
    }

    private void UpdateWindowStateVisuals()
    {
        var maximized = WindowState == WindowState.Maximized;
        Shell.Margin = new Thickness(maximized ? 0 : 1);
        Shell.BorderThickness = new Thickness(maximized ? 0 : 1);
        MaxButton.Content = maximized ? "❐" : "□";
    }

    private void TitleBar_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.Source is Visual visual &&
            (visual is Button || visual.FindAncestorOfType<Button>() is not null)) return;
        if (e.ClickCount == 2) { ToggleMaximize(); return; }
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) BeginMoveDrag(e);
    }

    private void Minimize_Click(object? sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void Maximize_Click(object? sender, RoutedEventArgs e) => ToggleMaximize();

    private void Close_Click(object? sender, RoutedEventArgs e) => Close();

    private void ToggleMaximize() =>
        WindowState = WindowState == WindowState.Maximized
            ? WindowState.Normal
            : WindowState.Maximized;

    private void Resize_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        BeginResizeDrag(WindowEdge.SouthEast, e);
        e.Handled = true;
    }

    private void FitAll_Click(object? sender, RoutedEventArgs e) => MapView.FitAll();

    private void FitRoute_Click(object? sender, RoutedEventArgs e) => MapView.FitRoute();

    private void ZoomIn_Click(object? sender, RoutedEventArgs e) => MapView.ZoomBy(1.3);

    private void ZoomOut_Click(object? sender, RoutedEventArgs e) => MapView.ZoomBy(0.77);
}
