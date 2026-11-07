using System.Text;
using System.Text.Json;
using HikingPicker.Models;

namespace HikingPicker.DAL;

/// <summary>把账户、偏好与收藏保存到 %LOCALAPPDATA%\HikingPicker\users.json（仅本机）。</summary>
public sealed class JsonUserStore : IUserStore
{
    public static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "HikingPicker", "users.json");

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    public UserDatabase Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return new UserDatabase();
            var json = File.ReadAllText(FilePath, Encoding.UTF8);
            var db = JsonSerializer.Deserialize<UserDatabase>(json, Options);
            if (db is null) return new UserDatabase();
            db.Users ??= new List<UserAccount>();
            foreach (var user in db.Users)
            {
                user.Preference ??= new UserPreference();
                user.Preference.Stars ??= new List<string>();
                user.Preference.RecentNames ??= new List<string>();
                user.Preference.Tags ??= new List<string>();
                user.Preference.RouteChoices ??= new Dictionary<string, string>(StringComparer.Ordinal);
            }
            return db;
        }
        catch (Exception)
        {
            return new UserDatabase();
        }
    }

    public void Save(UserDatabase database)
    {
        try
        {
            var dir = Path.GetDirectoryName(FilePath);
            if (string.IsNullOrEmpty(dir)) return;
            Directory.CreateDirectory(dir);
            var json = JsonSerializer.Serialize(database, Options);
            File.WriteAllText(FilePath, json, Encoding.UTF8);
        }
        catch (Exception)
        {
            // 偏好写盘失败不影响主流程
        }
    }
}
