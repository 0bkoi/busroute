namespace BusRoute.Core.Model;

/// <summary>
/// 一个用户账号（不含密码）。
/// </summary>
public class UserAccount
{
    /// <summary>
    /// 创建用户账号对象。
    /// </summary>
    /// <param name="name">用户名。</param>
    /// <param name="role">用户身份。</param>
    public UserAccount(string name, UserRole role)
    {
        Name = name;
        Role = role;
    }

    /// <summary>用户名，在所有用户中唯一。</summary>
    public string Name { get; }

    /// <summary>用户身份：普通用户或管理员。</summary>
    public UserRole Role { get; }
}