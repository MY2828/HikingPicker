using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using HikingPicker.BLL;
using HikingPicker.DAL;
using HikingPicker.Desktop.ViewModels;
using HikingPicker.Models;

namespace HikingPicker.Desktop.Views;

/// <summary>
/// 景区高清图集窗口。主窗口持有同一个 IPhotoLibrary 实例传进来，
/// 保证封面、图集、缓存与联网开关状态一致。
/// </summary>
public partial class PhotoWindow : Window
{
    private readonly IPhotoLibrary? _library;
    private readonly IFileDialogService? _dialog;
    private PhotoGalleryViewModel? _vm;

    public PhotoWindow()
    {
        InitializeComponent();
        LoadWindowIcon();
        UpdateWindowStateVisuals();
    }

    public PhotoWindow(HikeSpot spot, IPhotoLibrary library, IFileDialogService dialog) : this()
    {
        _library = library;
        _dialog = dialog;
        Attach(spot);
    }

    /// <summary>窗口已开着时切到另一个景区，避免连点卡片弹出一堆窗口。</summary>
    public void SwitchTo(HikeSpot spot)
    {
        if (_library is null || _dialog is null) return;
        Attach(spot);
        Activate();
    }

    private void Attach(HikeSpot spot)
    {
        var vm = new PhotoGalleryViewModel(spot, _library!, _dialog!);
        vm.CloseRequested += Close;
        _vm = vm;
        DataContext = vm;
        Title = "景区图集 · " + spot.Name;
        _ = vm.ReloadAsync(false);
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

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { Close(); e.Handled = true; return; }
        if (_vm is not null && e.Key == Key.Left)
        { _vm.PrevCommand.Execute(null); e.Handled = true; return; }
        if (_vm is not null && e.Key == Key.Right)
        { _vm.NextCommand.Execute(null); e.Handled = true; return; }
        base.OnKeyDown(e);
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
}
