namespace BusRoute.Gui.ViewModels;

/// <summary>
/// 界面上一个可以点的站名：点了跳到“站点”页看这个站。
/// </summary>
public class StopLink
{
    /// <summary>
    /// 创建一个可以点的站名。
    /// </summary>
    /// <param name="id">站点编号。</param>
    /// <param name="name">站名。</param>
    /// <param name="note">写在站名右边的补充说明，例如从起点站开过来要多少分钟；没有就是空字符串。</param>
    public StopLink(int id, string name, string note = "")
    {
        Id = id;
        Name = name;
        Note = note;
    }

    /// <summary>站点编号。</summary>
    public int Id { get; }

    /// <summary>站名。</summary>
    public string Name { get; }

    /// <summary>写在站名右边的补充说明。</summary>
    public string Note { get; }
}