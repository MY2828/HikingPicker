using Avalonia.Controls;
using Avalonia.Platform.Storage;
using HikingPicker.BLL;

namespace HikingPicker.Desktop.Services;

public sealed class FileDialogService : IFileDialogService
{
    private readonly Window _window;

    public FileDialogService(Window window) => _window = window;

    public async Task<IReadOnlyList<string>> PickOpenFilesAsync()
    {
        var files = await _window.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "导入 GPX 轨迹或 CSV 路线表",
            AllowMultiple = true,
            FileTypeFilter = new[]
            {
                new FilePickerFileType("GPX 轨迹") { Patterns = new[] { "*.gpx" } },
                new FilePickerFileType("CSV 路线表") { Patterns = new[] { "*.csv" } }
            }
        });

        return files.Select(f => f.TryGetLocalPath())
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Select(p => p!)
            .ToList();
    }

    public async Task<string?> PickSavePathAsync(string suggestedName)
    {
        var extension = Path.GetExtension(suggestedName).TrimStart('.').ToLowerInvariant();
        var type = extension switch
        {
            "gpx" => new FilePickerFileType("GPX 轨迹") { Patterns = new[] { "*.gpx" } },
            "jpg" or "jpeg" or "png" or "webp" or "bmp" =>
                new FilePickerFileType("图片") { Patterns = new[] { "*.jpg", "*.jpeg", "*.png", "*.webp", "*.bmp" } },
            _ => new FilePickerFileType("CSV 表格") { Patterns = new[] { "*.csv" } }
        };

        var file = await _window.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "导出路线",
            SuggestedFileName = suggestedName,
            DefaultExtension = extension,
            ShowOverwritePrompt = true,
            FileTypeChoices = new[] { type }
        });

        return file?.TryGetLocalPath();
    }
}
