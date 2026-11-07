using HikingPicker.DAL;
using HikingPicker.Models;

namespace HikingPicker.BLL;

/// <summary>
/// 在线/离线自动切换：联网时补充 OSM 路线元数据，断网时使用内置库与上次缓存。
/// 在线数据只作为补充，永不覆盖离线精选库和官方名录。
/// </summary>
public sealed class OnlineHikeService
{
    private readonly IHikeRepository _repository;
    private readonly IOnlineHikeProvider _provider;

    public bool IsOnline { get; private set; }
    public string StatusText { get; private set; } = "离线模式 · 正在尝试连接开放数据";
    public int OnlineCount { get; private set; }

    public event Action? StateChanged;

    public OnlineHikeService(IHikeRepository repository, IOnlineHikeProvider provider)
    {
        _repository = repository;
        _provider = provider;
    }

    /// <summary>启动时先恢复上次缓存，保证断网也能看到之前的在线结果。</summary>
    public void LoadCache()
    {
        var cached = _repository.LoadOnlineCache();
        if (cached.Count == 0) return;
        _repository.AddOrReplace(cached);
        OnlineCount = cached.Count;
        StatusText = $"离线模式 · 已载入 {cached.Count} 条上次缓存的在线路线";
    }

    public async Task RefreshAsync(string? provinceName, CancellationToken ct = default)
    {
        var province = ProvinceCatalog.Find(provinceName)
                       ?? ProvinceCatalog.Find("广东")
                       ?? throw new InvalidOperationException("省份目录为空");

        StatusText = $"正在检索 {province.Name} 的在线开放步道…";
        StateChanged?.Invoke();

        var result = await _provider.QueryByProvinceAsync(province, ct);
        if (result.Success)
        {
            _repository.AddOrReplace(result.Spots);
            _repository.SaveOnlineCache(result.Spots);
            IsOnline = true;
            OnlineCount = result.Spots.Count;
            StatusText = result.Spots.Count > 0
                ? $"在线已连接 · {result.Message}"
                : $"在线已连接 · {province.Name} 区域暂无 OSM 徒步路线记录，内置库照常可用";
        }
        else
        {
            IsOnline = false;
            StatusText = result.Message + "，内置路线库照常可用";
        }
        StateChanged?.Invoke();
    }

    /// <summary>按需拉取一条在线路线的轨迹几何，并写回内存供轨迹预览使用。</summary>
    public async Task<bool> EnsureTrackAsync(HikeSpot spot, CancellationToken ct = default)
    {
        if (spot.HasTrack) return true;
        if (spot.OsmRelationId is not long id) return false;

        var points = await _provider.FetchTrackAsync(id, ct);
        if (points.Count < 2) return false;

        spot.TrackPoints = points.ToList();
        _repository.AddOrReplace(new[] { spot });
        return true;
    }
}
