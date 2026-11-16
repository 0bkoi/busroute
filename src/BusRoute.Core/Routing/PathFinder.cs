namespace BusRoute.Core.Routing;

/// <summary>
/// 最短路搜索：用 Dijkstra 算法在公交图上找代价最小的路径。
/// </summary>
public static class PathFinder
{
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
    /// <returns>这条边的代价，一定不是负数。</returns>
    public static long GetCost(Edge edge, Strategy strategy)
    {
        switch (strategy)
        {
            case Strategy.FewestTransfers:
                // 每换乘一次加一个 Big，所以先比换乘次数，次数相同再比分钟数。
                return edge.IsTransfer ? Big + edge.Minutes : edge.Minutes;

            case Strategy.FewestStops:
                // 每坐一站加一个 Big，所以先比站数，站数相同再比分钟数。
                return edge.IsTransfer ? edge.Minutes : Big + edge.Minutes;

            default:
                // 最短时间：代价就是分钟数。
                return edge.Minutes;
        }
    }

    /// <summary>
    /// 找从起点站到终点站代价最小的路径。
    /// </summary>
    /// <param name="graph">公交图。</param>
    /// <param name="fromStopId">起点站编号。</param>
    /// <param name="toStopId">终点站编号。</param>
    /// <param name="strategy">选路策略。</param>
    /// <returns>依次经过的节点编号；到不了时返回 null。</returns>
    public static List<int>? FindPath(TransitGraph graph, int fromStopId, int toStopId, Strategy strategy)
    {
        int nodeCount = graph.NodeCount;

        // dist[n]：目前已知的、从起点到节点 n 的最小代价。
        long[] dist = new long[nodeCount];

        // prev[n]：在这条最小代价的路上，n 的前一个节点；-1 表示没有。
        int[] prev = new int[nodeCount];

        // done[n]：节点 n 的最小代价是否已经确定。
        bool[] done = new bool[nodeCount];

        // isTarget[n]：节点 n 是否在终点站上。
        bool[] isTarget = new bool[nodeCount];

        for (int n = 0; n < nodeCount; n++)
        {
            dist[n] = Infinity;
            prev[n] = -1;
        }

        List<int> targets = graph.GetNodesAtStop(toStopId);
        for (int i = 0; i < targets.Count; i++)
        {
            isTarget[targets[i]] = true;
        }

        // 小顶堆：每次取出的是代价最小的节点。
        PriorityQueue<int, long> queue = new PriorityQueue<int, long>();

        // 起点站上可以上任何一条经过它的线路，所以这些节点的代价都是 0。
        List<int> starts = graph.GetNodesAtStop(fromStopId);
        for (int i = 0; i < starts.Count; i++)
        {
            dist[starts[i]] = 0;
            queue.Enqueue(starts[i], 0);
        }

        // 找到的终点节点；-1 表示还没找到。
        int found = -1;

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

            // 第一个被取出的终点节点就是答案：堆里剩下的代价都不比它小。
            if (isTarget[node])
            {
                found = node;
                break;
            }

            // 松弛：看看经过 node 再走一条边，能不能让邻居的代价变小。
            List<Edge> edges = graph.GetEdges(node);
            for (int i = 0; i < edges.Count; i++)
            {
                Edge edge = edges[i];
                long newDist = dist[node] + GetCost(edge, strategy);
                if (newDist < dist[edge.To])
                {
                    dist[edge.To] = newDist;
                    prev[edge.To] = node;
                    queue.Enqueue(edge.To, newDist);
                }
            }
        }

        if (found == -1)
        {
            return null;
        }

        // 从终点沿着 prev 一路往回走到起点，再把顺序倒过来。
        List<int> path = new List<int>();
        for (int n = found; n != -1; n = prev[n])
        {
            path.Add(n);
        }

        path.Reverse();
        return path;
    }
}