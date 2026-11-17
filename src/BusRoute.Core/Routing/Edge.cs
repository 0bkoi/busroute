using BusRoute.Core.Model;

namespace BusRoute.Core.Routing;

/// <summary>
/// 图中的一条有向边。共五种，见 <see cref="EdgeKind"/>。
/// </summary>
public readonly struct Edge
{
    /// <summary>
    /// 创建一条边。
    /// </summary>
    /// <param name="to">边指向的节点编号。</param>
    /// <param name="minutes">走这条边花的分钟数。</param>
    /// <param name="kind">边的种类。</param>
    /// <param name="meters">步行边走多少米；其他边是 0。</param>
    /// <param name="mode">上车边上的是哪种车（规划时可以只坐公交或只坐地铁）；其他边不用管。</param>
    public Edge(int to, int minutes, EdgeKind kind, int meters = 0, TransitMode mode = TransitMode.Bus)
    {
        To = to;
        Minutes = minutes;
        Kind = kind;
        Meters = meters;
        Mode = mode;
    }

    /// <summary>边指向的节点编号。</summary>
    public int To { get; }

    /// <summary>走这条边花的分钟数：乘车边是站间时间，上车边是等车时间，步行边是步行时间，其他是 0。</summary>
    public int Minutes { get; }

    /// <summary>边的种类。</summary>
    public EdgeKind Kind { get; }

    /// <summary>步行边走多少米；其他边是 0。</summary>
    public int Meters { get; }

    /// <summary>上车边上的是哪种车；其他边不用管。</summary>
    public TransitMode Mode { get; }
}