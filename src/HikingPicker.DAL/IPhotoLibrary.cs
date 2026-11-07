using HikingPicker.Models;

namespace HikingPicker.DAL;

/// <summary>
/// 景区图片库。优先级：本地照片 → 联网检索并缓存的真实图片 → 内置意境示意图。
/// 所有返回值都是本地文件路径，UI 层不直接接触网络。
/// </summary>
public interface IPhotoLibrary
{
    /// <summary>用户放照片的目录，启动时自动建好。</summary>
    string LocalPhotoDirectory { get; }

    /// <summary>是否允许联网检索。关闭后完全离线，只用本地照片与内置意境图。</summary>
    bool OnlineEnabled { get; set; }

    /// <summary>最近一次联网结果，用于界面如实反馈状态。</summary>
    string LastOnlineStatus { get; }

    /// <summary>同步拿到封面（不联网）：本地照片第一张，或内置意境图。</summary>
    PhotoItem GetInstantCover(HikeSpot spot);

    /// <summary>
    /// 取图集。maxOnline 为最多下载几张网络图片；forceRefresh 会清掉旧缓存重新检索。
    /// 返回值末尾恒有一张内置意境图，保证任何情况下点开都有内容。
    /// </summary>
    Task<IReadOnlyList<PhotoItem>> GetPhotosAsync(
        HikeSpot spot, int maxOnline = 5, bool forceRefresh = false, CancellationToken ct = default);
}
