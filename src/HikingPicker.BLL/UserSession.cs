using System.Security.Cryptography;
using System.Text;
using HikingPicker.DAL;
using HikingPicker.Models;

namespace HikingPicker.BLL;

/// <summary>
/// 当前登录会话。所有用户态数据（筛选、候选、最近查看、路线选择）都挂在
/// UserPreference 上，切换账户时整体换一份，彼此不干扰。
/// </summary>
public sealed class UserSession
{
    private readonly IUserStore _store;
    private readonly UserDatabase _db;
    private static readonly UserPreference Fallback = new();

    public UserSession(IUserStore store)
    {
        _store = store;
        _db = store.Load();
    }

    public event Action<UserAccount?>? UserChanged;

    public UserAccount? CurrentUser { get; private set; }
    public bool IsLoggedIn => CurrentUser is not null;
    public bool IsGuest => CurrentUser?.IsGuest == true;
    public bool HasUsers => _db.Users.Count > 0;
    public string? LastUserName => _db.LastUserName;
    public IReadOnlyList<UserAccount> Users => _db.Users.Where(u => !u.IsGuest).ToList();
    public UserPreference Pref => CurrentUser?.Preference ?? Fallback;
    public string DisplayName => CurrentUser?.DisplayName ?? "未登录";

    /// <summary>创建新账户并登录；返回错误文本，成功返回 null。</summary>
    public string? Register(string userName, string displayName, string password)
    {
        userName = userName.Trim();
        if (userName.Length is < 2 or > 20) return "用户名需为 2–20 个字符";
        if (userName == UserPreference.GuestUserName) return "这个用户名已保留";
        if (password.Length < 4) return "密码至少 4 位";
        if (_db.Users.Any(u => string.Equals(u.UserName, userName, StringComparison.OrdinalIgnoreCase)))
            return "这个用户名已经存在";

        var salt = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        var account = new UserAccount
        {
            UserName = userName,
            DisplayName = string.IsNullOrWhiteSpace(displayName) ? userName : displayName.Trim(),
            Salt = salt,
            PasswordHash = Hash(password, salt),
            CreatedAt = DateTime.Now,
            LastLoginAt = DateTime.Now,
            Preference = new UserPreference()
        };

        // 首次注册时把旧的全局 stars.json 迁进来，老数据不丢。
        if (_db.Users.Count == 0)
        {
            var legacy = new JsonStarStore().Load();
            if (legacy.Count > 0) account.Preference.Stars = legacy.Distinct(StringComparer.Ordinal).ToList();
        }

        _db.Users.Add(account);
        SignIn(account);
        return null;
    }

    /// <summary>校验密码登录；返回错误文本，成功返回 null。</summary>
    public string? Login(string userName, string password)
    {
        var account = _db.Users.FirstOrDefault(u =>
            string.Equals(u.UserName, userName.Trim(), StringComparison.OrdinalIgnoreCase));
        if (account is null) return "没有这个用户，先创建一个账户";
        if (account.IsGuest) return "游客模式无需密码";
        if (!FixedTimeEquals(account.PasswordHash, Hash(password, account.Salt)))
            return "密码不对，再试一次";
        SignIn(account);
        return null;
    }

    /// <summary>不建账户直接体验；游客的偏好同样保存在本机。</summary>
    public void LoginAsGuest()
    {
        var guest = _db.Users.FirstOrDefault(u => u.IsGuest);
        if (guest is null)
        {
            guest = new UserAccount
            {
                UserName = UserPreference.GuestUserName,
                DisplayName = "游客",
                CreatedAt = DateTime.Now,
                Preference = new UserPreference()
            };
            _db.Users.Add(guest);
        }
        SignIn(guest);
    }

    public void Logout()
    {
        Save();
        CurrentUser = null;
        UserChanged?.Invoke(null);
    }

    /// <summary>把当前偏好写回本机文件。</summary>
    public void Save()
    {
        if (CurrentUser is not null) CurrentUser.LastLoginAt = DateTime.Now;
        _store.Save(_db);
    }

    public void SavePreference(Action<UserPreference> edit)
    {
        if (CurrentUser is null) return;
        edit(Pref);
        Save();
    }

    private void SignIn(UserAccount account)
    {
        if (CurrentUser is not null && !ReferenceEquals(CurrentUser, account)) Save();
        account.LastLoginAt = DateTime.Now;
        account.Preference ??= new UserPreference();
        CurrentUser = account;
        _db.LastUserName = account.UserName;
        _store.Save(_db);
        UserChanged?.Invoke(account);
    }

    private static string Hash(string password, string saltHex)
    {
        byte[] salt;
        try { salt = Convert.FromHexString(saltHex); }
        catch (FormatException) { salt = Array.Empty<byte>(); }
        var hash = Rfc2898DeriveBytes.Pbkdf2(
            password, salt, 120_000, HashAlgorithmName.SHA256, 32);
        return Convert.ToHexString(hash);
    }

    private static bool FixedTimeEquals(string a, string b) =>
        CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(a), Encoding.UTF8.GetBytes(b));
}
