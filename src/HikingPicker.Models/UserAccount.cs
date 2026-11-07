using System.Text.Json.Serialization;

namespace HikingPicker.Models;

/// <summary>
/// 本地账户。仅用于在这台电脑上区分不同使用者的收藏与偏好，
/// 不联网、不上传、不存明文密码（存 PBKDF2 salt + hash）。
/// </summary>
public sealed class UserAccount
{
    public string UserName { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string Salt { get; set; } = string.Empty;
    public string PasswordHash { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; } = DateTime.Now;
    public DateTime LastLoginAt { get; set; } = DateTime.Now;
    public UserPreference Preference { get; set; } = new();

    /// <summary>游客账户没有密码。</summary>
    [JsonIgnore]
    public bool IsGuest => UserName == UserPreference.GuestUserName;
}

/// <summary>
/// 用户的长期偏好：筛选条件、候选清单、最近查看、每条线路选过的路线。
/// 登录时自动恢复，退出时自动保存。
/// </summary>
public sealed class UserPreference
{
    public const string GuestUserName = "__guest__";

    public string Province { get; set; } = "全部省份";
    public string City { get; set; } = "全部城市";
    public string Level { get; set; } = "全部强度";
    public string Sort { get; set; } = "默认（强度 → 耗时）";
    public string Season { get; set; } = "全部季节";
    public string Popularity { get; set; } = "全部热度";
    public string Terrain { get; set; } = "全部地形";
    public string TrackSource { get; set; } = "全部轨迹";
    public string Keyword { get; set; } = string.Empty;
    public List<string> Tags { get; set; } = new();
    public List<string> Stars { get; set; } = new();

    /// <summary>最近查看过的线路名，最新的排前面。</summary>
    public List<string> RecentNames { get; set; } = new();

    /// <summary>线路名 → 上次选中的路线 Id，重新打开时自动选中。</summary>
    public Dictionary<string, string> RouteChoices { get; set; } = new(StringComparer.Ordinal);

    public string LastSelectedName { get; set; } = string.Empty;
    public int MainTabIndex { get; set; }

    public string FilterSummary
    {
        get
        {
            var parts = new List<string>();
            if (Province != "全部省份") parts.Add(Province);
            if (City != "全部城市") parts.Add(City);
            if (Level != "全部强度") parts.Add(Level);
            if (Season != "全部季节") parts.Add(Season);
            if (Popularity != "全部热度") parts.Add(Popularity);
            if (Terrain != "全部地形") parts.Add(Terrain);
            if (TrackSource != "全部轨迹") parts.Add(TrackSource);
            if (!string.IsNullOrWhiteSpace(Keyword)) parts.Add("搜索「" + Keyword + "」");
            if (Tags.Count > 0) parts.Add(Tags.Count + " 个看点");
            return parts.Count == 0 ? "全部线路（未设置筛选）" : string.Join(" · ", parts);
        }
    }
}

/// <summary>users.json 的根节点。</summary>
public sealed class UserDatabase
{
    public int Version { get; set; } = 1;
    public string? LastUserName { get; set; }
    public List<UserAccount> Users { get; set; } = new();
}
