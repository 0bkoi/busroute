namespace BusRoute.Core.Model;

/// <summary>
/// 用户身份。数据库里存的是对应的整数。
/// </summary>
public enum UserRole
{
    /// <summary>普通用户：只能查询。</summary>
    User = 0,

    /// <summary>管理员：可以查询，也可以增删改线路、站点和用户。</summary>
    Admin = 1,
}