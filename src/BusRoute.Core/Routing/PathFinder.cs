namespace BusRoute.Core.Routing;

/// <summary>
/// 最短路搜索：用 Dijkstra 算法在公交图上找代价最小的路径。
/// </summary>
public static class PathFinder
{
    /// <summary>默认的步行上限（米）：换乘时、以及从起点走到车站、从车站走到终点时，最多走这么远。</summary>
    public const int DefaultMaxWalkMeters = 500;

    /// <summary>
    /// “一个很大的数”。比任何路线的总分钟数都大，
    /// 用来让换乘次数（或站数）优先于时间参与比较。
    /// </summary>
    private const long Big = 1_000_000;

    /// <summary>表示“还没有找到到达这个节点的路”。</summary>
    private const long Infinity = long.MaxValue;

    /// <summary>
    /// 计算走一条边的代价。三种策略只在这里不同。
    /// </summary>
    /// <param name="edge">要走的边。</param>
    /// <param name="strategy">选路策略。</param>
    /// <returns>代价，越小越好。</returns>
    public static long GetCost(Edge edge, Strategy strategy)
    {
        switch (strategy)
        {
            case Strategy.FewestTransfers:
                // 每上一次车加一个 Big，所以先比上车次数（也就是换乘次数），次数相同再比分钟数。
                return edge.Kind == EdgeKind.Board ? Big + edge.Minutes : edge.Minutes;

            case Strategy.FewestStops:
                // 每坐一站加一个 Big，所以先比站数，站数相同再比分钟数。上车边也坐了一站。
                return edge.Kind == EdgeKind.Ride || edge.Kind == EdgeKind.Board ? Big + edge.Minutes : edge.Minutes;

            default:
                // 最短时间：代价就是分钟数。
                return edge.Minutes;
        }
    }

    /// <summary>
    /// 找从一个站到另一个站代价最小的路径。
    /// </summary>
    /// <param name="graph">公交图。</param>
    /// <param name="fromStopId">起点站编号。</param>
    /// <param name="toStopId">终点站编号。</param>
    /// <param name="strategy">选路策略。</param>
    /// <param name="maxWalkMeters">换乘时最多走多少米。</param>
    /// <returns>依次经过的节点编号；到不了时返回 null。</returns>
    public static List<int>? FindPath(
        TransitGraph graph, int fromStopId, int toStopId, Strategy strategy, int maxWalkMeters = DefaultMaxWalkMeters)
    {
        List<WalkLink> starts = graph.StartLinks(Endpoint.AtStop(fromStopId), maxWalkMeters);
        List<WalkLink> ends = graph.EndLinks(Endpoint.AtStop(toStopId), maxWalkMeters);
        return FindPath(graph, starts, ends, strategy, maxWalkMeters);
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
    /// <param name="strategy">选路策略。</param>
    /// <param name="maxWalkMeters">步行边最多走多少米，超过的当作没有这条边。</param>
    /// <returns>依次经过的节点编号（不含虚拟终点）；到不了时返回 null。</returns>
    public static List<int>? FindPath(
        TransitGraph graph, List<WalkLink> starts, List<WalkLink> ends, Strategy strategy, int maxWalkMeters)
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

            // 松弛：看看经过 node 再走一条边，能不能让邻居的代价变小。
            List<Edge> edges = graph.GetEdges(node);
            for (int i = 0; i < edges.Count; i++)
            {
                Edge edge = edges[i];

                // 走得比上限还远的步行边，当作没有。
                if (edge.Kind == EdgeKind.Walk && edge.Meters > maxWalkMeters)
                {
                    continue;
                }

                Relax(dist, prev, queue, node, edge.To, dist[node] + GetCost(edge, strategy));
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