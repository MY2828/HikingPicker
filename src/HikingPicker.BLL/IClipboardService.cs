namespace HikingPicker.BLL;

/// <summary>剪贴板由 UI 层实现，业务层只依赖这个抽象。</summary>
public interface IClipboardService
{
    Task SetTextAsync(string text);
}
