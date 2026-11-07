using System.Text;
using System.Text.Json;

namespace HikingPicker.DAL;

/// <summary>把候选清单持久化到 %LOCALAPPDATA%\HikingPicker\stars.json。</summary>
public sealed class JsonStarStore : IStarStore
{
    private static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "HikingPicker",
        "stars.json");

    public IReadOnlyCollection<string> Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return Array.Empty<string>();
            var json = File.ReadAllText(FilePath, Encoding.UTF8);
            return JsonSerializer.Deserialize<List<string>>(json) ?? new List<string>();
        }
        catch
        {
            return Array.Empty<string>();
        }
    }

    public void Save(IEnumerable<string> names)
    {
        try
        {
            var dir = Path.GetDirectoryName(FilePath);
            if (string.IsNullOrEmpty(dir)) return;
            Directory.CreateDirectory(dir);
            var json = JsonSerializer.Serialize(names.ToList(), new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(FilePath, json, Encoding.UTF8);
        }
        catch
        {
            // 收藏属于辅助功能，写盘失败不影响主流程
        }
    }
}
