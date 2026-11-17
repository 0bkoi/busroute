namespace BusRoute.Core.Routing;

/// <summary>
/// 一次最短路搜索的过程记录：节点按“代价被确定”的先后顺序排好，用来回放搜索过程（地图上的水漫动画）。
/// <para>
/// 交给 <see cref="PathFinder.FindPath(TransitGraph, List{WalkLink}, List{WalkLink}, RouteOptions, SearchTrace?)"/>，
/// 搜索时每确定一个节点就记一条。不传就不记，搜索本身不受影响。
/// </para>
/// </summary>
public sealed class SearchTrace
{
    /// <summary>按确定的先后顺序排好的节点。</summary>
    private readonly List<SettledNode> _settled = new List<SettledNode>();

    /// <summary>按确定的先后顺序排好的节点。代价不会减小，这是 Dijkstra 算法保证的。</summary>
    public IReadOnlyList<SettledNode> Settled
    {
        get { return _settled; }
    }

    /// <summary>
    /// 换成站点的顺序：一个站的任意一个节点第一次被确定，就算这个站被搜到了。
    /// 同时给出它是从哪个站过来的，用来在地图上画搜索树。
    /// </summary>
    /// <param name="graph">搜索用的公交图。</param>
    /// <returns>按被搜到的先后顺序排好的站，每个站只出现一次。</returns>
    public List<SettledStop> ToStops(TransitGraph graph)
    {
        // 节点 → 它在最短路上的前一个节点。被确定的节点，前一个节点一定更早被确定，所以查得到。
        Dictionary<int, int> previous = new Dictionary<int, int>(_settled.Count);
        HashSet<int> seen = new HashSet<int>();
        List<SettledStop> stops = new List<SettledStop>();

        foreach (SettledNode item in _settled)
        {
            previous[item.Node] = item.Previous;
            int stopId = graph.GetStopId(item.Node);
            if (!seen.Add(stopId))
            {
                continue;
            }

            // 沿着前一个节点往回找，找到第一个不在本站的节点，它所在的站就是“从哪个站过来的”。
            // entry 是本站里紧接在它后面的那个节点，也就是进入本站的那条边的终点。
            int entry = item.Node;
            int from = item.Previous;
            while (from != -1 && graph.GetStopId(from) == stopId)
            {
                entry = from;
                from = previous[from];
            }

            // 两个站点节点之间只有步行边（上车边是从站点节点连到下一站的线路节点），所以两头都是站点节点就是走过来的。
            int fromStopId = from == -1 ? -1 : graph.GetStopId(from);
            bool walked = from != -1 && !graph.IsLineNode(from) && !graph.IsLineNode(entry);
            stops.Add(new SettledStop(stopId, item.Cost, fromStopId, walked));
        }

        return stops;
    }

    /// <summary>
    /// 记下一个刚被确定的节点。
    /// </summary>
    /// <param name="node">节点编号。</param>
    /// <param name="cost">它的最小代价。</param>
    /// <param name="previous">最小代价路径上它的前一个节点；起点节点是 -1。</param>
    internal void Add(int node, long cost, int previous)
    {
        _settled.Add(new SettledNode(node, cost, previous));
    }
}

/// <summary>
/// 搜索中被确定的一个节点。
/// </summary>
/// <param name="Node">节点编号。</param>
/// <param name="Cost">从起点到它的最小代价。</param>
/// <param name="Previous">最小代价路径上它的前一个节点；起点节点是 -1。</param>
public readonly record struct SettledNode(int Node, long Cost, int Previous);

/// <summary>
/// 搜索中被搜到的一个站。
/// </summary>
/// <param name="StopId">站点编号。</param>
/// <param name="Cost">第一次到达这个站的代价。</param>
/// <param name="FromStopId">是从哪个站过来的；起点附近的站是 -1。</param>
/// <param name="Walked">是不是从 <paramref name="FromStopId"/> 走过来的；false 表示坐车过来的（或者是起点附近的站）。</param>
public readonly record struct SettledStop(int StopId, long Cost, int FromStopId, bool Walked = false);