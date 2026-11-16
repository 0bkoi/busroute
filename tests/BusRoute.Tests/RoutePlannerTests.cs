using BusRoute.Core.Model;
using BusRoute.Core.Routing;

namespace BusRoute.Tests;

/// <summary>
/// 乘车方案的测试，使用和最短路测试相同的网络：
/// 直达线: A-P-Q-R-S-Z，每段 6 分钟
/// 慢线甲 A-M 20 分钟，慢线乙 M-Z 20 分钟
/// 快线甲 A-U-V，快线乙 V-W-Z，每段 2 分钟
/// 换乘等车 5 分钟。
/// </summary>
public class RoutePlannerTests
{
    private const int A = 1;
    private const int Z = 9;

    private static Line[] BuildLines()
    {
        return new Line[]
        {
            new Line(1, "直达线", "06:00", "22:00", new int[] { A, 2, 3, 4, 5, Z }, new int[] { 6, 6, 6, 6, 6 }),
            new Line(2, "慢线甲", "06:00", "22:00", new int[] { A, 6 }, new int[] { 20 }),
            new Line(3, "慢线乙", "06:00", "22:00", new int[] { 6, Z }, new int[] { 20 }),
            new Line(4, "快线甲", "05:30", "23:00", new int[] { A, 7, 8 }, new int[] { 2, 2 }),
            new Line(5, "快线乙", "06:10", "21:00", new int[] { 8, 10, Z }, new int[] { 2, 2 }),
        };
    }

    private static TransitGraph BuildGraph()
    {
        return new TransitGraph(BuildLines(), new FixedTransferWait(5));
    }

    [Fact]
    public void ShortestTimePlanHasTwoSegmentsAndCountsWaiting()
    {
        Itinerary? plan = RoutePlanner.Plan(BuildGraph(), A, Z, Strategy.ShortestTime);

        Assert.NotNull(plan);
        Assert.Equal(2, plan.Segments.Count);
        Assert.Equal(1, plan.TransferCount);
        Assert.Equal(8, plan.RideMinutes);
        Assert.Equal(5, plan.WaitMinutes);
        Assert.Equal(13, plan.TotalMinutes);
        Assert.Equal(4, plan.StopCount);
    }

    [Fact]
    public void SegmentsListStopsAndCarryLineInfo()
    {
        Itinerary plan = RoutePlanner.Plan(BuildGraph(), A, Z, Strategy.ShortestTime)!;

        // 第一段：快线甲，A 上车，8 号站下车。
        Assert.Equal("快线甲", plan.Segments[0].Line.Name);
        Assert.Equal(new List<int> { A, 7, 8 }, plan.Segments[0].StopIds);
        Assert.Equal(4, plan.Segments[0].Minutes);
        Assert.Equal("05:30", plan.Segments[0].Line.FirstBus);

        // 第二段：在 8 号站换快线乙，坐到 Z。
        Assert.Equal("快线乙", plan.Segments[1].Line.Name);
        Assert.Equal(new List<int> { 8, 10, Z }, plan.Segments[1].StopIds);
        Assert.Equal("21:00", plan.Segments[1].Line.LastBus);
    }

    [Fact]
    public void FewestTransfersPlanIsDirect()
    {
        Itinerary plan = RoutePlanner.Plan(BuildGraph(), A, Z, Strategy.FewestTransfers)!;

        Assert.Equal(0, plan.TransferCount);
        Assert.Equal(0, plan.WaitMinutes);
        Assert.Equal(30, plan.TotalMinutes);
        Assert.Equal(5, plan.StopCount);
    }

    [Fact]
    public void FewestStopsPlanRidesTwoStops()
    {
        Itinerary plan = RoutePlanner.Plan(BuildGraph(), A, Z, Strategy.FewestStops)!;

        Assert.Equal(2, plan.StopCount);
        Assert.Equal(45, plan.TotalMinutes);
    }

    [Fact]
    public void PartialRideOnlyCountsStopsActuallyRidden()
    {
        // 从直达线中间的 3 号站坐到 5 号站：只坐两站，12 分钟。
        Itinerary plan = RoutePlanner.Plan(BuildGraph(), 3, 5, Strategy.ShortestTime)!;

        Assert.Single(plan.Segments);
        Assert.Equal(new List<int> { 3, 4, 5 }, plan.Segments[0].StopIds);
        Assert.Equal(12, plan.TotalMinutes);
    }

    [Fact]
    public void UnreachableGivesNull()
    {
        Assert.Null(RoutePlanner.Plan(BuildGraph(), Z, A, Strategy.ShortestTime));
    }

    [Fact]
    public void SameStopIsRejected()
    {
        Assert.Throws<ArgumentException>(() => RoutePlanner.Plan(BuildGraph(), A, A, Strategy.ShortestTime));
    }

    [Fact]
    public void DirectLinesRespectDirection()
    {
        Line[] lines = BuildLines();

        List<Line> direct = RoutePlanner.FindDirectLines(lines, A, Z);
        Assert.Single(direct);
        Assert.Equal("直达线", direct[0].Name);

        // 反方向没有直达。
        Assert.Empty(RoutePlanner.FindDirectLines(lines, Z, A));

        // A 到 8 号站只有快线甲直达。
        Assert.Equal("快线甲", RoutePlanner.FindDirectLines(lines, A, 8)[0].Name);
    }
}