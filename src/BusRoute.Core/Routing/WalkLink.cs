namespace BusRoute.Core.Routing;

/// <summary>
/// 起点或终点和图之间的一段连接：从起点走到图里的某个节点（或者从某个节点走到终点），要走多少米、多少分钟。
/// 起点终点就是站点时，米数和分钟数都是 0。
/// </summary>
public readonly struct WalkLink
{
    /// <summary>
    /// 创建一段连接。
    /// </summary>
    /// <param name="node">图里的节点编号。</param>
    /// <param name="meters">要走的米数。</param>
    /// <param name="minutes">要走的分钟数。</param>
    public WalkLink(int node, int meters, int minutes)
    {
        Node = node;
        Meters = meters;
        Minutes = minutes;
    }

    /// <summary>图里的节点编号。</summary>
    public int Node { get; }

    /// <summary>要走的米数。</summary>
    public int Meters { get; }

    /// <summary>要走的分钟数。</summary>
    public int Minutes { get; }
}