using BusRoute.Core.Model;

namespace BusRoute.Core.Routing;

/// <summary>
/// 路线规划：把最短路算出的节点序列整理成人能看懂的乘车方案。
/// </summary>
public static class RoutePlanner
{
    /// <summary>
    /// 规划从起点站到终点站的乘车方案。
    /// </summary>
    /// <param name="graph">公交图。</param>
    /// <param name="fromStopId">起点站编号。</param>
    /// <param name="toStopId">终点站编号。</param>
    /// <param name="strategy">选路策略。</param>
    /// <returns>乘车方案；到不了时返回 null。</returns>
    /// <exception cref="ArgumentException">起点和终点是同一个站时抛出。</exception>
    public static Itinerary? Plan(TransitGraph graph, int fromStopId, int toStopId, Strategy strategy)
    {
        if (fromStopId == toStopId)
        {
            throw new ArgumentException("起点和终点不能是同一个站。", nameof(toStopId));
        }

        List<int>? path = PathFinder.FindPath(graph, fromStopId, toStopId, strategy);
        if (path == null)
        {
            return null;
        }

        return BuildItinerary(graph, path);
    }

    /// <summary>
    /// 把节点序列整理成乘车方案：沿着路径一条边一条边地走，
    /// 遇到乘车边就把下一站记进当前这一段，遇到换乘边就结束当前段、开始新的一段。
    /// </summary>
    /// <param name="graph">公交图。</param>
    /// <param name="path">最短路算出的节点序列，至少有一个节点。</param>
    /// <returns>乘车方案。</returns>
    public static Itinerary BuildItinerary(TransitGraph graph, List<int> path)
    {
        Itinerary itinerary = new Itinerary();

        // 当前正在乘坐的这一段，从路径的第一个节点开始。
        RideSegment current = new RideSegment(graph.GetLine(path[0]), graph.GetStopId(path[0]));
        itinerary.Segments.Add(current);

        for (int i = 0; i + 1 < path.Count; i++)
        {
            int from = path[i];
            int to = path[i + 1];
            Edge edge = FindEdge(graph, from, to);

            if (edge.IsTransfer)
            {
                // 换乘：等车时间计入总等待，然后在同一个站换上新线路，开始新的一段。
                itinerary.WaitMinutes += edge.Minutes;
                current = new RideSegment(graph.GetLine(to), graph.GetStopId(to));
                itinerary.Segments.Add(current);
            }
            else
            {
                // 乘车：往前坐一站。
                current.StopIds.Add(graph.GetStopId(to));
                current.Minutes += edge.Minutes;
                itinerary.RideMinutes += edge.Minutes;
            }
        }

        return itinerary;
    }

    /// <summary>
    /// 找出所有能从起点站直达终点站的线路（不换乘）。
    /// </summary>
    /// <param name="lines">所有线路。</param>
    /// <param name="fromStopId">起点站编号。</param>
    /// <param name="toStopId">终点站编号。</param>
    /// <returns>直达线路列表；没有直达线路时为空。</returns>
    public static List<Line> FindDirectLines(Line[] lines, int fromStopId, int toStopId)
    {
        List<Line> result = new List<Line>();
        for (int l = 0; l < lines.Length; l++)
        {
            // 线路是单方向的，所以必须先经过起点站，之后再经过终点站。
            bool passedFrom = false;
            for (int p = 0; p < lines[l].StopIds.Length; p++)
            {
                int stopId = lines[l].StopIds[p];
                if (passedFrom && stopId == toStopId)
                {
                    result.Add(lines[l]);
                    break;
                }

                if (stopId == fromStopId)
                {
                    passedFrom = true;
                }
            }
        }

        return result;
    }

    /// <summary>
    /// 在图里找从一个节点到另一个节点的那条边。
    /// </summary>
    /// <param name="graph">公交图。</param>
    /// <param name="from">出发节点。</param>
    /// <param name="to">到达节点。</param>
    /// <returns>连接这两个节点的边。</returns>
    /// <exception cref="InvalidOperationException">两个节点之间没有边时抛出，说明路径不是这张图算出来的。</exception>
    private static Edge FindEdge(TransitGraph graph, int from, int to)
    {
        List<Edge> edges = graph.GetEdges(from);
        for (int i = 0; i < edges.Count; i++)
        {
            if (edges[i].To == to)
            {
                return edges[i];
            }
        }

        throw new InvalidOperationException("路径中相邻的两个节点之间没有边。");
    }
}