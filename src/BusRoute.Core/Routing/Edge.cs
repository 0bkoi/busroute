namespace BusRoute.Core.Routing;

/// <summary>
/// 图中的一条有向边。乘车边连接同一线路的相邻两站，换乘边连接同一站上的两条线路。
/// </summary>
public readonly struct Edge
{
    /// <summary>
    /// 创建一条边。
    /// </summary>
    /// <param name="to">边指向的节点编号。</param>
    /// <param name="minutes">走这条边花的分钟数。</param>
    /// <param name="isTransfer">是否为换乘边。</param>
    public Edge(int to, int minutes, bool isTransfer)
    {
        To = to;
        Minutes = minutes;
        IsTransfer = isTransfer;
    }

    /// <summary>边指向的节点编号。</summary>
    public int To { get; }

    /// <summary>走这条边花的分钟数：乘车边是站间时间，换乘边是等车时间。</summary>
    public int Minutes { get; }

    /// <summary>true 表示换乘边，false 表示乘车边。</summary>
    public bool IsTransfer { get; }
}