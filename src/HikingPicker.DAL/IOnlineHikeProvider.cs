using HikingPicker.Models;

namespace HikingPicker.DAL;

public sealed record OnlineQueryResult(bool Success, string Message, IReadOnlyList<HikeSpot> Spots);

/// <summary>在线开放数据提供方。只取路线元数据与几何，不加载任何地图底图。</summary>
public interface IOnlineHikeProvider
{
    Task<OnlineQueryResult> QueryByProvinceAsync(ProvinceInfo province, CancellationToken ct = default);

    /// <summary>按关系 ID 拉取一条路线的真实轨迹点。</summary>
    Task<IReadOnlyList<TrackPoint>> FetchTrackAsync(long relationId, CancellationToken ct = default);
}
