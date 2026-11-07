using Avalonia;
using Avalonia.Controls;
using HikingPicker.BLL;

namespace HikingPicker.Desktop.Services;

public sealed class ClipboardService : IClipboardService
{
    private readonly Window _window;

    public ClipboardService(Window window) => _window = window;

    public Task SetTextAsync(string text)
    {
        var clipboard = TopLevel.GetTopLevel(_window)?.Clipboard;
        return clipboard is null ? Task.CompletedTask : clipboard.SetTextAsync(text);
    }
}
