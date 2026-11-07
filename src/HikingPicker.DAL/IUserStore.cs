using HikingPicker.Models;

namespace HikingPicker.DAL;

/// <summary>本地账户与偏好的持久化接口；表现层与业务层不直接碰文件。</summary>
public interface IUserStore
{
    UserDatabase Load();
    void Save(UserDatabase database);
}
