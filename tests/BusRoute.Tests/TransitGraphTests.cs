using BusRoute.Core.Model;
using BusRoute.Core.Routing;

namespace BusRoute.Tests;

/// <summary>
/// 建图的测试。使用的小网络：
/// 1路: A(1) -3分-> B(2) -4分-> C(3)
/// 2路: D(4) -2分-> B(2) -5分-> E(5)
/// 节点编号：线路节点 0..5（1路的 A、B、C，2路的 D、B、E），
/// 然后每个站两个站点节点，按站第一次出现的顺序 A、B、C、D、E：A 到站 6、A 出发 7，B 到站 8、B 出发 9，……，E 到站 14、E 出发 15。
/// </summary>
public class TransitGraphTests
{
    private static TransitGraph BuildSample()
    {
        Line line1 = new Line(1, "1路", "06:00", "22:00", new int[] { 1, 2, 3 }, new int[] { 3, 4 });
        Line line2 = new Line(2, "2路", "06:30", "21:30", new int[] { 4, 2, 5 }, new int[] { 2, 5 });
        return new TransitGraph(new Line[] { line1, line2 }, new StoredTravelTime(5));
    }

    [Fact]
    public void NodeCountIsLineNodesPlusTwoPerStop()
    {
        // 6 个线路节点，加上 5 个站各 2 个站点节点。
        Assert.Equal(16, BuildSample().NodeCount);
    }

    [Fact]
    public void NodesAreNumberedLineByLineThenStopByStop()
    {
        TransitGraph graph = BuildSample();

        // 节点 4 是 2路的第 1 站，也就是 B。
        Assert.True(graph.IsLineNode(4));
        Assert.Equal("2路", graph.GetLine(4).Name);
        Assert.Equal(2, graph.GetStopId(4));

        // B 是第 2 个出现的站（序号 1），到站节点 6 + 2×1 = 8，出发节点 9。
        Assert.Equal(8, graph.ArriveNode(2));
        Assert.Equal(9, graph.DepartNode(2));
        Assert.False(graph.IsLineNode(8));
        Assert.Equal(2, graph.GetStopId(8));
        Assert.Throws<ArgumentException>(() => graph.GetLine(8));
    }

    [Fact]
    public void FirstStopOnlyRidesOn()
    {
        // 节点 0 是 1路的起点站 A：只有一条乘车边通向节点 1（B），3 分钟；在起点站下车没有意义，所以没有下车边。
        List<Edge> edges = BuildSample().GetEdges(0);
        Assert.Single(edges);
        Assert.Equal(1, edges[0].To);
        Assert.Equal(3, edges[0].Minutes);
        Assert.Equal(EdgeKind.Ride, edges[0].Kind);
    }

    [Fact]
    public void LastStopOnlyGetsOff()
    {
        // 节点 2 是 1路的终点站 C：只有一条下车边，通向 C 的到站节点 10。
        List<Edge> edges = BuildSample().GetEdges(2);
        Assert.Single(edges);
        Assert.Equal(10, edges[0].To);
        Assert.Equal(EdgeKind.Alight, edges[0].Kind);
        Assert.Equal(0, edges[0].Minutes);
    }

    [Fact]
    public void TransferGoesThroughTheStopNodes()
    {
        TransitGraph graph = BuildSample();

        // B 站上有两个线路节点：1路的节点 1 和 2路的节点 4。
        Assert.Equal(new List<int> { 1, 4 }, graph.GetNodesAtStop(2));

        // 在 B 站从 1路换到 2路：节点 1 下车到 8（B 到站），原地不走到 9（B 出发），
        // 上车并坐到 2路的下一站 E（节点 5），等车 5 分钟加乘车 5 分钟。
        Assert.Contains(graph.GetEdges(1), e => e.To == 8 && e.Kind == EdgeKind.Alight);
        Assert.Contains(graph.GetEdges(8), e => e.To == 9 && e.Kind == EdgeKind.Stay);
        Assert.Contains(graph.GetEdges(9), e => e.To == 5 && e.Kind == EdgeKind.Board && e.Minutes == 10);

        // 上车边不连到 B 站自己的线路节点，所以不能“上车后马上下车”。
        Assert.DoesNotContain(graph.GetEdges(9), e => e.To == 4 || e.To == 1);

        // 反方向也能换：B 出发也能上 1路，坐到 C（节点 2），等车 5 加乘车 4。
        Assert.Contains(graph.GetEdges(9), e => e.To == 2 && e.Kind == EdgeKind.Board && e.Minutes == 9);
    }

    [Fact]
    public void UnknownStopHasNoNodes()
    {
        TransitGraph graph = BuildSample();
        Assert.Empty(graph.GetNodesAtStop(999));
        Assert.Equal(-1, graph.ArriveNode(999));
        Assert.Equal(-1, graph.DepartNode(999));
    }

    [Fact]
    public void NearbyStopsGetWalkEdgesOnlyFromArriveToDepart()
    {
        // 两条线路没有共同的站，但 B 和 F 相距约 300 米；G 离 B 约 3 公里。
        Stop[] stops =
        {
            new Stop(1, "A", 32.000, 118.700),
            new Stop(2, "B", 32.010, 118.700),
            new Stop(6, "F", 32.0127, 118.700),
            new Stop(7, "G", 32.040, 118.700),
        };
        Line line1 = new Line(1, "1路", "06:00", "22:00", new int[] { 1, 2 }, new int[] { 3 });
        Line line3 = new Line(3, "3路", "06:00", "22:00", new int[] { 6, 7 }, new int[] { 4 });
        TransitGraph graph = new TransitGraph(new Line[] { line1, line3 }, new StoredTravelTime(5), stops);

        // B 到站 → F 出发：步行，距离是直线距离乘 1.3，约 390 米，按每分钟 80 米算要 5 分钟。
        Edge walk = graph.GetEdges(graph.ArriveNode(2)).Find(e => e.Kind == EdgeKind.Walk && e.To == graph.DepartNode(6));
        Assert.Equal(EdgeKind.Walk, walk.Kind);
        Assert.InRange(walk.Meters, 380, 400);
        Assert.Equal(5, walk.Minutes);

        // 出发节点没有步行边（走完必须上车），离得太远的 G 也没有。
        Assert.DoesNotContain(graph.GetEdges(graph.DepartNode(2)), e => e.Kind == EdgeKind.Walk);
        Assert.DoesNotContain(graph.GetEdges(graph.ArriveNode(2)), e => e.To == graph.DepartNode(7));
    }

    [Fact]
    public void LineRejectsWrongNumberOfSegments()
    {
        Assert.Throws<ArgumentException>(
            () => new Line(1, "坏线路", "06:00", "22:00", new int[] { 1, 2, 3 }, new int[] { 3 }));
    }

    [Fact]
    public void LineRejectsNonPositiveMinutes()
    {
        Assert.Throws<ArgumentException>(
            () => new Line(1, "坏线路", "06:00", "22:00", new int[] { 1, 2 }, new int[] { 0 }));
    }

    /// <summary>测试用的时间来源：乘车一律 10 分钟，等车一律 1 分钟，步行一律 2 分钟，不看线路里存的值。</summary>
    private sealed class ConstantTime : ITravelTimeSource
    {
        public int GetRideMinutes(Line line, int position)
        {
            return 10;
        }

        public int GetWaitMinutes(int stopId, Line toLine)
        {
            return 1;
        }

        public int GetWalkMinutes(int meters)
        {
            return 2;
        }
    }

    [Fact]
    public void SpeedsChangeEdgeMinutes()
    {
        // 车速快一倍，乘车时间减半；等车时间直接用设置的值。
        Line line1 = new Line(1, "1路", "06:00", "22:00", new int[] { 1, 2, 3 }, new int[] { 4, 6 });
        TravelSpeeds speeds = new TravelSpeeds { BusKmh = TravelSpeeds.StandardBusKmh * 2, BusWaitMinutes = 3 };
        TransitGraph graph = new TransitGraph(new Line[] { line1 }, new StoredTravelTime(speeds));

        Assert.Equal(2, graph.GetEdges(0)[0].Minutes);
        Assert.Contains(graph.GetEdges(graph.DepartNode(1)), e => e.Kind == EdgeKind.Board && e.Minutes == 3 + 2);
    }

    [Fact]
    public void MetroUsesMetroSpeedAndWait()
    {
        // 录入的 7 分钟按标准车速估算；地铁车速是标准的两倍，就是 3.5 分钟，四舍五入为 4。等车用地铁的值。
        Line metro = new Line(1, "地铁1号线", "06:00", "22:00", new int[] { 1, 2 }, new int[] { 7 }, mode: TransitMode.Metro);
        TravelSpeeds speeds = new TravelSpeeds { MetroKmh = TravelSpeeds.StandardBusKmh * 2, MetroWaitMinutes = 3 };
        StoredTravelTime time = new StoredTravelTime(speeds);

        Assert.Equal(4, time.GetRideMinutes(metro, 0));
        Assert.Equal(3, time.GetWaitMinutes(1, metro));

        // 上车边带着地铁这种方式，规划时才能按方式过滤。
        TransitGraph graph = new TransitGraph(new Line[] { metro }, time);
        Assert.Contains(graph.GetEdges(graph.DepartNode(1)), e => e.Kind == EdgeKind.Board && e.Mode == TransitMode.Metro);
    }

    [Fact]
    public void WalkMinutesFollowWalkSpeed()
    {
        StoredTravelTime slow = new StoredTravelTime(new TravelSpeeds { WalkMetersPerMinute = 50 });

        Assert.Equal(8, slow.GetWalkMinutes(400));
        Assert.Equal(1, slow.GetWalkMinutes(10));
    }

    [Fact]
    public void EdgeMinutesComeFromTimeSource()
    {
        // 换一个时间来源，图里的分钟数就跟着变，说明建图没有绕过接口。
        Line line1 = new Line(1, "1路", "06:00", "22:00", new int[] { 1, 2, 3 }, new int[] { 3, 4 });
        Line line2 = new Line(2, "2路", "06:30", "21:30", new int[] { 4, 2, 5 }, new int[] { 2, 5 });
        TransitGraph graph = new TransitGraph(new Line[] { line1, line2 }, new ConstantTime());

        Assert.Equal(10, graph.GetEdges(0)[0].Minutes);
        // 上车边：等车 1 分钟加乘车 10 分钟。
        Assert.Contains(graph.GetEdges(graph.DepartNode(2)), e => e.Kind == EdgeKind.Board && e.Minutes == 11);
    }

    [Fact]
    public void StoredTravelTimeRejectsNonPositiveWait()
    {
        Assert.Throws<ArgumentException>(() => new StoredTravelTime(0));
    }
}