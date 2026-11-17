using BusRoute.Core.Model;
using BusRoute.Core.Routing;

namespace BusRoute.Tests;

/// <summary>
/// 搜索过程记录的测试。网络和 <see cref="PathFinderTests"/> 一样：从 A(1) 到 Z(9) 有直达线、两条慢线、两条快线。
/// </summary>
public class SearchTraceTests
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

    private static (List<int>? Path, SearchTrace Trace) Search(TransitGraph graph, Strategy strategy)
    {
        RouteOptions options = new RouteOptions(strategy);
        SearchTrace trace = new SearchTrace();
        List<WalkLink> starts = graph.StartLinks(Endpoint.AtStop(A), options.MaxWalkMeters);
        List<WalkLink> ends = graph.EndLinks(Endpoint.AtStop(Z), options.MaxWalkMeters);
        return (PathFinder.FindPath(graph, starts, ends, options, trace), trace);
    }

    /// <summary>Dijkstra 的核心性质：节点被确定的先后顺序，代价只增不减。</summary>
    [Theory]
    [InlineData(Strategy.ShortestTime)]
    [InlineData(Strategy.FewestTransfers)]
    [InlineData(Strategy.FewestStops)]
    public void CostsNeverDecrease(Strategy strategy)
    {
        SearchTrace trace = Search(BuildNetwork(), strategy).Trace;

        Assert.NotEmpty(trace.Settled);
        for (int i = 1; i < trace.Settled.Count; i++)
        {
            Assert.True(trace.Settled[i - 1].Cost <= trace.Settled[i].Cost);
        }
    }

    /// <summary>每个节点只被确定一次，并且它的前一个节点比它更早被确定。</summary>
    [Fact]
    public void EachNodeSettledOnceAfterItsPrevious()
    {
        SearchTrace trace = Search(BuildNetwork(), Strategy.ShortestTime).Trace;

        HashSet<int> settled = new HashSet<int>();
        foreach (SettledNode item in trace.Settled)
        {
            Assert.True(item.Previous == -1 || settled.Contains(item.Previous));
            Assert.True(settled.Add(item.Node));
        }
    }

    /// <summary>找到的路径上的节点都在记录里，并且按路径的先后被确定。</summary>
    [Fact]
    public void PathNodesAppearInOrder()
    {
        (List<int>? path, SearchTrace trace) = Search(BuildNetwork(), Strategy.ShortestTime);

        Assert.NotNull(path);
        List<int> order = trace.Settled.Select(item => item.Node).ToList();
        List<int> positions = path.Select(node => order.IndexOf(node)).ToList();
        Assert.DoesNotContain(-1, positions);
        Assert.Equal(positions.Order().ToList(), positions);
    }

    /// <summary>记不记录，找到的路径都一样。</summary>
    [Fact]
    public void TracingDoesNotChangeResult()
    {
        TransitGraph graph = BuildNetwork();
        foreach (Strategy strategy in Enum.GetValues<Strategy>())
        {
            List<int>? plain = PathFinder.FindPath(graph, A, Z, new RouteOptions(strategy));
            Assert.Equal(plain, Search(graph, strategy).Path);
        }
    }

    /// <summary>换成站点后：每个站只出现一次，起点站最先、没有来处，其他站的来处都更早出现。</summary>
    [Fact]
    public void StopsAreUniqueAndComeFromEarlierStops()
    {
        TransitGraph graph = BuildNetwork();
        List<SettledStop> stops = Search(graph, Strategy.ShortestTime).Trace.ToStops(graph);

        Assert.Equal(A, stops[0].StopId);
        Assert.Equal(-1, stops[0].FromStopId);
        HashSet<int> seen = new HashSet<int>();
        foreach (SettledStop stop in stops)
        {
            Assert.True(stop.FromStopId == -1 || seen.Contains(stop.FromStopId));
            Assert.True(seen.Add(stop.StopId));
        }

        Assert.Contains(Z, seen);
    }

    /// <summary>快线 2 分钟一站，所以时间最短时先搜到快线上的站 7，再搜到直达线上的站 2。</summary>
    [Fact]
    public void ShortestTimeReachesFastLineFirst()
    {
        TransitGraph graph = BuildNetwork();
        List<int> order = Search(graph, Strategy.ShortestTime).Trace.ToStops(graph).Select(stop => stop.StopId).ToList();

        Assert.True(order.IndexOf(7) < order.IndexOf(2));
    }

    /// <summary>站 3 离站 2 只有一百多米、没有车连着，只能走过去；站 2 是坐车到的。</summary>
    [Fact]
    public void WalkedStopsAreMarked()
    {
        Line[] lines = new Line[]
        {
            new Line(1, "甲线", "06:00", "22:00", new int[] { 1, 2 }, new int[] { 5 }),
            new Line(2, "乙线", "06:00", "22:00", new int[] { 3, 4 }, new int[] { 5 }),
        };
        Stop[] stops = new Stop[]
        {
            new Stop(1, "一", 32.000, 118.000),
            new Stop(2, "二", 32.010, 118.000),
            new Stop(3, "三", 32.011, 118.000),
            new Stop(4, "四", 32.020, 118.000),
        };
        TransitGraph graph = new TransitGraph(lines, new StoredTravelTime(5), stops);
        RouteOptions options = new RouteOptions();
        SearchTrace trace = new SearchTrace();
        PathFinder.FindPath(
            graph,
            graph.StartLinks(Endpoint.AtStop(1), options.MaxWalkMeters),
            graph.EndLinks(Endpoint.AtStop(4), options.MaxWalkMeters),
            options,
            trace);
        Dictionary<int, SettledStop> byId = trace.ToStops(graph).ToDictionary(stop => stop.StopId);

        Assert.False(byId[1].Walked);
        Assert.False(byId[2].Walked);
        Assert.True(byId[3].Walked);
        Assert.Equal(2, byId[3].FromStopId);
        Assert.False(byId[4].Walked);
        Assert.Equal(3, byId[4].FromStopId);
    }
}