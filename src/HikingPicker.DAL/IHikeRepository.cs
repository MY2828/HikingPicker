using HikingPicker.Models;

namespace HikingPicker.DAL;

/// <summary>数据层契约：离线库、用户导入库与在线缓存统一在这里汇合。</summary>
public interface IHikeRepository
{
    IReadOnlyList<HikeSpot> GetAll();

    /// <summary>合并一批记录（同名覆盖），不落盘。用于在线检索结果。</summary>
    void AddOrReplace(IEnumerable<HikeSpot> spots);

    /// <summary>导入用户自己的线路，立即持久化到本地存储。</summary>
    void Import(IEnumerable<HikeSpot> spots);

    IReadOnlyList<HikeSpot> GetImported();

    /// <summary>删除一条自建导入记录，返回是否删掉。</summary>
    bool RemoveImported(string name);

    void SaveOnlineCache(IEnumerable<HikeSpot> spots);
    IReadOnlyList<HikeSpot> LoadOnlineCache();
}
