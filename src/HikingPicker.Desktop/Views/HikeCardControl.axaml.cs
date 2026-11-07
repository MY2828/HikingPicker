using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using HikingPicker.Desktop.ViewModels;

namespace HikingPicker.Desktop.Views;

/// <summary>卡片自身的悬停高亮与单击选中；不依赖 DataTemplate 内的事件转发。</summary>
public partial class HikeCardControl : UserControl
{
    public HikeCardControl() => InitializeComponent();

    private void Card_PointerEnter(object? sender, PointerEventArgs e)
    {
        if (DataContext is HikeCardViewModel vm) vm.SetHovered(true);
    }

    private void Card_PointerLeave(object? sender, PointerEventArgs e)
    {
        if (DataContext is HikeCardViewModel vm) vm.SetHovered(false);
    }

    private void Card_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        // 点在卡片内部按钮上时交给按钮自己的命令，避免"点星标顺带选中"。
        if (IsInsideButton(e.Source)) return;
        if (DataContext is HikeCardViewModel vm) vm.ViewDetailCommand.Execute(null);
    }

    private static bool IsInsideButton(object? source) =>
        source is Visual visual &&
        (visual is Button || visual.FindAncestorOfType<Button>() is not null);
}
