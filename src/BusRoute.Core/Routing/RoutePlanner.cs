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
    /// <param name="maxWalkMeters">最多走多少米。</param>
    /// <returns>乘车方案；到不了时返回 null。</returns>
    /// <exception cref="ArgumentException">起点和终点是同一个站时抛出。</exception>
    public static Itinerary? Plan(
        TransitGraph graph, int fromStopId, int toStopId, Strategy strategy, int maxWalkMeters = PathFinder.DefaultMaxWalkMeters)
    {
        if (fromStopId == toStopId)
        {
            throw new ArgumentException("起点和终点不能是同一个站。", nameof(toStopId));
        }

        return Plan(graph, Endpoint.AtStop(fromStopId), Endpoint.AtStop(toStopId), strategy, maxWalkMeters);
    }

    /// <summary>
    /// 规划从起点到终点的出行方案。起点和终点可以是站点，也可以是任意位置。
    /// </summary>
    /// <param name="graph">公交图。</param>
    /// <param name="from">起点。</param>
    /// <param name="to">终点。</param>
    /// <param name="strategy">选路策略。</param>
    /// <param name="maxWalkMeters">每一段步行最多走多少米。</param>
    /// <returns>出行方案；到不了时返回 null。</returns>
    public static Itinerary? Plan(TransitGraph graph, Endpoint from, Endpoint to, Strategy strategy, int maxWalkMeters)
    {
        List<WalkLink> starts = graph.StartLinks(from, maxWalkMeters);
        List<WalkLink> ends = graph.EndLinks(to, maxWalkMeters);
        List<int>? path = PathFinder.FindPath(graph, starts, ends, strategy, maxWalkMeters);
        if (path == null)
        {
            return null;
        }

        // 路径从哪个起点节点开始、到哪个终点节点结束，开头和结尾各要走多远。
        WalkLink start = FindLink(starts, path[0]);
        WalkLink end = FindLink(ends, path[path.Count - 1]);
        return BuildItinerary(graph, path, start, end);
    }

    /// <summary>
    /// 把节点序列整理成出行方案：沿着路径一条边一条边地看，
    /// 乘车边把下一站记进当前这一段；上车边开始新的一段；步行边记下要走多远，算到下一次上车（或者最后到终点）前面。
    /// 下车边和原地不走的边不用记什么。
    /// </summary>
    /// <param name="graph">公交图。</param>
    /// <param name="path">最短路算出的节点序列，至少有一个节点。</param>
    /// <param name="start">开头要走的那一段（从起点走到第一个节点）。</param>
    /// <param name="end">结尾要走的那一段（从最后一个节点走到终点）。</param>
    /// <returns>出行方案。</returns>
    public static Itinerary BuildItinerary(TransitGraph graph, List<int> path, WalkLink start, WalkLink end)
    {
        Itinerary itinerary = new Itinerary();

        // 当前正在乘坐的这一段；还没上车或者已经下车时为 null。
        RideSegment? current = null;

        // 攒着还没算到哪一段头上的步行。
        int walkMeters = start.Meters;
        int walkMinutes = start.Minutes;

        for (int i = 0; i + 1 < path.Count; i++)
        {
            int from = path[i];
            int to = path[i + 1];
            Edge edge = FindEdge(graph, from, to);

            if (edge.Kind == EdgeKind.Board)
            {
                // 上车并坐到下一站：开始新的一段，前面攒着的步行算在这一段前面。
                // 上车边直接连到下一站，所以上车站是同一条线路的前一个节点（编号小 1）。
                // 这条边的分钟数 = 等车 + 第一站的乘车时间，乘车时间就是前一个节点到这里的乘车边的分钟数。
                int boardNode = to - 1;
                int ride = FindEdge(graph, boardNode, to).Minutes;
                int wait = edge.Minutes - ride;

                // 第一次上车之前的等车不算“换乘等车”，从第二段开始才算。
                if (itinerary.Segments.Count > 0)
                {
                    itinerary.WaitMinutes += wait;
                }

                current = new RideSegment(graph.GetLine(to), graph.GetStopId(boardNode));
                current.WalkMetersBefore = walkMeters;
                current.WalkMinutesBefore = walkMinutes;
                current.StopIds.Add(graph.GetStopId(to));
                current.Minutes += ride;
                itinerary.RideMinutes += ride;
                itinerary.Segments.Add(current);
                walkMeters = 0;
                walkMinutes = 0;
            }
            else if (edge.Kind == EdgeKind.Ride && current != null)
            {
                // 乘车：往前坐一站。
                current.StopIds.Add(graph.GetStopId(to));
                current.Minutes += edge.Minutes;
                itinerary.RideMinutes += edge.Minutes;
            }
            else if (edge.Kind == EdgeKind.Walk)
            {
                // 步行：先攒着。
                walkMeters += edge.Meters;
                walkMinutes += edge.Minutes;
            }
            else if (edge.Kind == EdgeKind.Alight)
            {
                // 下车：这一段结束。
                current = null;
            }
        }

        itinerary.FinalWalkMeters = walkMeters + end.Meters;
        itinerary.FinalWalkMinutes = walkMinutes + end.Minutes;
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
    /// 在一组起点（或终点）连接里找指定节点的那一个。
    /// </summary>
    /// <param name="links">一组连接。</param>
    /// <param name="node">节点编号。</param>
    /// <returns>那个节点的连接；找不到时返回“不用走”的连接。</returns>
    private static WalkLink FindLink(List<WalkLink> links, int node)
    {
        for (int i = 0; i < links.Count; i++)
        {
            if (links[i].Node == node)
            {
                return links[i];
            }
        }

        return new WalkLink(node, 0, 0);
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