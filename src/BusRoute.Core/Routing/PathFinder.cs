namespace BusRoute.Core.Routing;

/// <summary>
/// 最短路搜索：用 Dijkstra 算法在公交图上找代价最小的路径。
/// </summary>
public static class PathFinder
{
    /// <summary>表示“还没有找到到达这个节点的路”。</summary>
    private const long Infinity = long.MaxValue;

    /// <summary>
    /// 找从一个站到另一个站代价最小的路径。
    /// </summary>
    /// <param name="graph">公交图。</param>
    /// <param name="fromStopId">起点站编号。</param>
    /// <param name="toStopId">终点站编号。</param>
    /// <param name="options">查询条件：策略和步行上限。</param>
    /// <returns>依次经过的节点编号；到不了时返回 null。</returns>
    public static List<int>? FindPath(TransitGraph graph, int fromStopId, int toStopId, RouteOptions options)
    {
        List<WalkLink> starts = graph.StartLinks(Endpoint.AtStop(fromStopId), options.MaxWalkMeters);
        List<WalkLink> ends = graph.EndLinks(Endpoint.AtStop(toStopId), options.MaxWalkMeters);
        return FindPath(graph, starts, ends, options);
    }

    /// <summary>
    /// 找代价最小的路径。起点和终点各给一组节点：
    /// 从哪个起点节点开始都行（开始时的代价是走到那里的时间），到达哪个终点节点都行（再加上从那里走到终点的时间）。
    /// <para>
    /// 实现上，终点那一组节点都连到一个“虚拟终点”（编号是 NodeCount），算法找的是到虚拟终点的最短路。
    /// 这样“到达不同终点节点后还要走不同的距离”也能正确比较。
    /// </para>
    /// </summary>
    /// <param name="graph">公交图。</param>
    /// <param name="starts">起点节点，以及走到那里的时间。</param>
    /// <param name="ends">终点节点，以及从那里走到终点的时间。</param>
    /// <param name="options">查询条件：每条边能不能走、代价多少，都问它。</param>
    /// <param name="trace">过程记录：不为 null 时，每确定一个节点就记进去（用来回放搜索过程）。</param>
    /// <returns>依次经过的节点编号（不含虚拟终点）；到不了时返回 null。</returns>
    public static List<int>? FindPath(
        TransitGraph graph, List<WalkLink> starts, List<WalkLink> ends, RouteOptions options, SearchTrace? trace = null)
    {
        int nodeCount = graph.NodeCount;

        // 虚拟终点的编号。所有数组都多开一格给它。
        int target = nodeCount;

        // dist[n]：目前已知的、从起点到节点 n 的最小代价。
        long[] dist = new long[nodeCount + 1];

        // prev[n]：在这条最小代价的路上，n 的前一个节点；-1 表示没有。
        int[] prev = new int[nodeCount + 1];

        // done[n]：节点 n 的最小代价是否已经确定。
        bool[] done = new bool[nodeCount + 1];

        // finish[n]：从节点 n 走到终点的代价；-1 表示 n 不是终点节点。
        long[] finish = new long[nodeCount];

        for (int n = 0; n <= nodeCount; n++)
        {
            dist[n] = Infinity;
            prev[n] = -1;
        }

        for (int n = 0; n < nodeCount; n++)
        {
            finish[n] = -1;
        }

        for (int i = 0; i < ends.Count; i++)
        {
            finish[ends[i].Node] = ends[i].Minutes;
        }

        // 小顶堆：每次取出的是代价最小的节点。
        PriorityQueue<int, long> queue = new PriorityQueue<int, long>();

        // 起点节点的代价是走到那里的时间（起点就是站点时是 0）。
        for (int i = 0; i < starts.Count; i++)
        {
            int node = starts[i].Node;
            if (starts[i].Minutes < dist[node])
            {
                dist[node] = starts[i].Minutes;
                queue.Enqueue(node, dist[node]);
            }
        }

        bool found = false;
        while (queue.Count > 0)
        {
            // 取出当前代价最小的节点。
            int node = queue.Dequeue();

            // 同一个节点可能被放进堆里多次，只处理第一次（代价最小的那次）。
            if (done[node])
            {
                continue;
            }

            done[node] = true;

            // 第一次取出虚拟终点时就是答案：堆里剩下的代价都不比它小。
            if (node == target)
            {
                found = true;
                break;
            }

            // 记下这个刚被确定的节点：它的代价从此不会再变。
            trace?.Add(node, dist[node], prev[node]);

            // 松弛：看看经过 node 再走一条边，能不能让邻居的代价变小。
            List<Edge> edges = graph.GetEdges(node);
            for (int i = 0; i < edges.Count; i++)
            {
                // 代价由查询条件决定；不能走的边（比如步行太远）跳过。
                if (options.TryGetCost(edges[i], out long cost))
                {
                    Relax(dist, prev, queue, node, edges[i].To, dist[node] + cost);
                }
            }

            // node 是终点节点：还可以从这里走到终点，也就是走向虚拟终点。
            if (finish[node] >= 0)
            {
                Relax(dist, prev, queue, node, target, dist[node] + finish[node]);
            }
        }

        if (!found)
        {
            return null;
        }

        // 从虚拟终点的前一个节点沿着 prev 一路往回走到起点，再把顺序倒过来。
        List<int> path = new List<int>();
        for (int n = prev[target]; n != -1; n = prev[n])
        {
            path.Add(n);
        }

        path.Reverse();
        return path;
    }

    /// <summary>
    /// 松弛一条边：如果经过 from 到达 to 的代价 newDist 比已知的小，就更新 to 的代价和前一个节点，并放进堆里。
    /// </summary>
    /// <param name="dist">各节点目前已知的最小代价。</param>
    /// <param name="prev">各节点在最小代价路径上的前一个节点。</param>
    /// <param name="queue">小顶堆。</param>
    /// <param name="from">出发节点。</param>
    /// <param name="to">到达节点。</param>
    /// <param name="newDist">经过 from 到达 to 的代价。</param>
    private static void Relax(long[] dist, int[] prev, PriorityQueue<int, long> queue, int from, int to, long newDist)
    {
        if (newDist < dist[to])
        {
            dist[to] = newDist;
            prev[to] = from;
            queue.Enqueue(to, newDist);
        }
    }
}