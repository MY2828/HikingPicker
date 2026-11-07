namespace HikingPicker.BLL;

/// <summary>表现层提供的文件选择能力，业务层只依赖这个接口。</summary>
public interface IFileDialogService
{
    Task<IReadOnlyList<string>> PickOpenFilesAsync();
    Task<string?> PickSavePathAsync(string suggestedName);
}
