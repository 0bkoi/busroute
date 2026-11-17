using BusRoute.Core.Model;
using BusRoute.Core.Routing;

namespace BusRoute.Tests;

/// <summary>
/// 最短路的测试。使用的网络里，从 A(1) 到 Z(9) 有三种走法，三种策略各选一种：
/// 直达线: A-P-Q-R-S-Z，每段 6 分钟：30 分钟，5 站，不换乘（换乘最少）
/// 慢线甲 A-M 20 分钟，慢线乙 M-Z 20 分钟：45 分钟，2 站，换乘 1 次（站数最少）
/// 快线甲 A-U-V，快线乙 V-W-Z，每段 2 分钟：13 分钟，4 站，换乘 1 次（时间最短）
/// </summary>
public class PathFinderTests
{
    private const int A = 1;
    private const int Z = 9;

    private static TransitGraph BuildNetwork()
    {
        Line[] lines = new Line[]
        {
            new Line(1, "直达线", "06:00", "22:00", new int[] { A, 2, 3, 4, 5, Z }, new int[] { 6, 6, 6, 6, 6 }),
            new Line(2, "慢线甲", "06:00", "22:00", new int[] { A, 6 }, new int[] { 20 }),
            new Line(3, "慢线乙", "06:00", "22:00", new int[] { 6, Z }, new int[] { 20 }),
            new Line(4, "快线甲", "06:00", "22:00", new int[] { A, 7, 8 }, new int[] { 2, 2 }),
            new Line(5, "快线乙", "06:00", "22:00", new int[] { 8, 10, Z }, new int[] { 2, 2 }),
        };
        return new TransitGraph(lines, new StoredTravelTime(5));
    }

    /// <summary>把路径上依次乘坐的线路名取出来（相邻重复的只留一个，站点节点跳过）。</summary>
    private static List<string> LineNames(TransitGraph graph, List<int> path)
    {
        List<string> names = new List<string>();
        for (int i = 0; i < path.Count; i++)
        {
            // 站点节点（到站、出发）不属于任何线路，跳过。
            if (!graph.IsLineNode(path[i]))
            {
                continue;
            }

            string name = graph.GetLine(path[i]).Name;
            if (names.Count == 0 || names[names.Count - 1] != name)
            {
                names.Add(name);
            }
        }

        return names;
    }

    [Fact]
    public void ShortestTimeTakesFastLines()
    {
        TransitGraph graph = BuildNetwork();
        List<int>? path = PathFinder.FindPath(graph, A, Z, new RouteOptions(Strategy.ShortestTime));

        Assert.NotNull(path);
        Assert.Equal(new List<string> { "快线甲", "快线乙" }, LineNames(graph, path));
    }

    [Fact]
    public void FewestTransfersTakesDirectLine()
    {
        TransitGraph graph = BuildNetwork();
        List<int>? path = PathFinder.FindPath(graph, A, Z, new RouteOptions(Strategy.FewestTransfers));

        Assert.NotNull(path);
        Assert.Equal(new List<string> { "直达线" }, LineNames(graph, path));
    }

    [Fact]
    public void FewestStopsTakesSlowLines()
    {
        TransitGraph graph = BuildNetwork();
        List<int>? path = PathFinder.FindPath(graph, A, Z, new RouteOptions(Strategy.FewestStops));

        Assert.NotNull(path);
        Assert.Equal(new List<string> { "慢线甲", "慢线乙" }, LineNames(graph, path));
    }

    [Fact]
    public void PathStartsAtOriginAndEndsAtDestination()
    {
        TransitGraph graph = BuildNetwork();
        List<int>? path = PathFinder.FindPath(graph, A, Z, new RouteOptions(Strategy.ShortestTime));

        Assert.NotNull(path);
        Assert.Equal(A, graph.GetStopId(path[0]));
        Assert.Equal(Z, graph.GetStopId(path[path.Count - 1]));
    }

    [Fact]
    public void ReturnsNullWhenUnreachable()
    {
        // 线路都是单方向的，从 Z 回不到 A。
        Assert.Null(PathFinder.FindPath(BuildNetwork(), Z, A, new RouteOptions(Strategy.ShortestTime)));
    }

    [Fact]
    public void ReturnsNullWhenStopIsUnknown()
    {
        Assert.Null(PathFinder.FindPath(BuildNetwork(), 999, Z, new RouteOptions(Strategy.ShortestTime)));
        Assert.Null(PathFinder.FindPath(BuildNetwork(), A, 999, new RouteOptions(Strategy.ShortestTime)));
    }

    [Fact]
    public void SameOriginAndDestinationStaysPut()
    {
        TransitGraph graph = BuildNetwork();
        List<int>? path = PathFinder.FindPath(graph, A, A, new RouteOptions(Strategy.ShortestTime));

        // 起点是 A 的到站节点，终点是 A 的出发节点，中间是一条“原地不走”的边，不坐车。
        Assert.NotNull(path);
        Assert.Equal(new List<int> { graph.ArriveNode(A), graph.DepartNode(A) }, path);
    }
}