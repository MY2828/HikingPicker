using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using HikingPicker.Desktop.Views;

namespace HikingPicker.Desktop;

public partial class App : Application
{
    /// <summary>启动参数 --guest：直接以游客身份进入主界面（界面校验与快速体验用）。</summary>
    public static bool AutoGuest { get; set; }

    /// <summary>启动参数 --view=map|detail|records|hover|scenic|photos：预置界面状态，便于界面校验。</summary>
    public static string? DebugView { get; set; }

    /// <summary>启动参数 --name=景区关键词：界面校验时预选指定景区。</summary>
    public static string? DebugPick { get; set; }

    /// <summary>无界面自检专用：关掉图片联网检索，保证 --selftest 全程离线。</summary>
    public static bool DisablePhotoOnline { get; set; }

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.MainWindow = new MainWindow();

        base.OnFrameworkInitializationCompleted();
    }
}
