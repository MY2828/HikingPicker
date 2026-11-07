using HikingPicker.DAL;

namespace HikingPicker.BLL;

/// <summary>
/// 让现有的 HikeService 收藏逻辑自动落到「当前登录用户」名下。
/// 业务层不用改一行筛选代码，切换账户时重建 Service 即可换一套收藏。
/// </summary>
public sealed class UserScopedStarStore : IStarStore
{
    private readonly UserSession _session;

    public UserScopedStarStore(UserSession session) => _session = session;

    public IReadOnlyCollection<string> Load() =>
        _session.Pref.Stars.Distinct(StringComparer.Ordinal).ToList();

    public void Save(IEnumerable<string> names)
    {
        _session.SavePreference(pref =>
            pref.Stars = names.Distinct(StringComparer.Ordinal).ToList());
    }
}
