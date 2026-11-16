using BusRoute.Core.Model;
using BusRoute.Core.Routing;

namespace BusRoute.Tests;

/// <summary>
/// 建图的测试。使用的小网络：
/// 1路: A(1) -3分-> B(2) -4分-> C(3)
/// 2路: D(4) -2分-> B(2) -5分-> E(5)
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
    public void NodeCountIsSumOfStopsOnAllLines()
    {
        Assert.Equal(6, BuildSample().NodeCount);
    }

    [Fact]
    public void NodesAreNumberedLineByLine()
    {
        TransitGraph graph = BuildSample();

        // 节点 4 应该是 2路的第 1 站，也就是 B。
        Assert.Equal("2路", graph.GetLine(4).Name);
        Assert.Equal(2, graph.GetStopId(4));
    }

    [Fact]
    public void RideEdgeGoesToNextStopWithSegmentMinutes()
    {
        TransitGraph graph = BuildSample();

        // 节点 0 是 1路的 A，只有一条乘车边通向节点 1（B），3 分钟。
        List<Edge> edges = graph.GetEdges(0);
        Assert.Single(edges);
        Assert.Equal(1, edges[0].To);
        Assert.Equal(3, edges[0].Minutes);
        Assert.False(edges[0].IsTransfer);
    }

    [Fact]
    public void LastStopHasNoRideEdge()
    {
        // 节点 2 是 1路的终点 C，没有别的线路经过，所以没有出边。
        Assert.Empty(BuildSample().GetEdges(2));
    }

    [Fact]
    public void SharedStopHasTransferEdgesBothWays()
    {
        TransitGraph graph = BuildSample();

        // B 站上有两个节点：1路的节点 1 和 2路的节点 4。
        Assert.Equal(new List<int> { 1, 4 }, graph.GetNodesAtStop(2));

        // 节点 1 的出边：乘车到 C，以及换乘到 2路。
        List<Edge> from1 = graph.GetEdges(1);
        Assert.Equal(2, from1.Count);
        Assert.Equal(4, from1[1].To);
        Assert.Equal(5, from1[1].Minutes);
        Assert.True(from1[1].IsTransfer);

        // 反方向也有换乘边。
        List<Edge> from4 = graph.GetEdges(4);
        Assert.Contains(from4, e => e.To == 1 && e.IsTransfer);
    }

    [Fact]
    public void UnknownStopHasNoNodes()
    {
        Assert.Empty(BuildSample().GetNodesAtStop(999));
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

    /// <summary>测试用的时间来源：乘车一律 10 分钟，等车一律 1 分钟，不看线路里存的值。</summary>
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
    }

    [Fact]
    public void EdgeMinutesComeFromTimeSource()
    {
        // 换一个时间来源，图里的分钟数就跟着变，说明建图没有绕过接口。
        Line line1 = new Line(1, "1路", "06:00", "22:00", new int[] { 1, 2, 3 }, new int[] { 3, 4 });
        Line line2 = new Line(2, "2路", "06:30", "21:30", new int[] { 4, 2, 5 }, new int[] { 2, 5 });
        TransitGraph graph = new TransitGraph(new Line[] { line1, line2 }, new ConstantTime());

        Assert.Equal(10, graph.GetEdges(0)[0].Minutes);
        Assert.Equal(1, graph.GetEdges(1)[1].Minutes);
    }

    [Fact]
    public void StoredTravelTimeRejectsNonPositiveWait()
    {
        Assert.Throws<ArgumentException>(() => new StoredTravelTime(0));
    }
}