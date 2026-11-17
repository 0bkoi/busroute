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
        return new TransitGraph(BuildLines(), new StoredTravelTime(5));
    }

    [Fact]
    public void ShortestTimePlanHasTwoSegmentsAndCountsWaiting()
    {
        Itinerary? plan = RoutePlanner.Plan(BuildGraph(), A, Z, new RouteOptions(Strategy.ShortestTime));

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
        Itinerary plan = RoutePlanner.Plan(BuildGraph(), A, Z, new RouteOptions(Strategy.ShortestTime))!;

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
        Itinerary plan = RoutePlanner.Plan(BuildGraph(), A, Z, new RouteOptions(Strategy.FewestTransfers))!;

        Assert.Equal(0, plan.TransferCount);
        Assert.Equal(0, plan.WaitMinutes);
        Assert.Equal(30, plan.TotalMinutes);
        Assert.Equal(5, plan.StopCount);
    }

    [Fact]
    public void FewestStopsPlanRidesTwoStops()
    {
        Itinerary plan = RoutePlanner.Plan(BuildGraph(), A, Z, new RouteOptions(Strategy.FewestStops))!;

        Assert.Equal(2, plan.StopCount);
        Assert.Equal(45, plan.TotalMinutes);
    }

    [Fact]
    public void PartialRideOnlyCountsStopsActuallyRidden()
    {
        // 从直达线中间的 3 号站坐到 5 号站：只坐两站，12 分钟。
        Itinerary plan = RoutePlanner.Plan(BuildGraph(), 3, 5, new RouteOptions(Strategy.ShortestTime))!;

        Assert.Single(plan.Segments);
        Assert.Equal(new List<int> { 3, 4, 5 }, plan.Segments[0].StopIds);
        Assert.Equal(12, plan.TotalMinutes);
    }

    [Fact]
    public void UnreachableGivesNull()
    {
        Assert.Null(RoutePlanner.Plan(BuildGraph(), Z, A, new RouteOptions(Strategy.ShortestTime)));
    }

    [Fact]
    public void SameStopIsRejected()
    {
        Assert.Throws<ArgumentException>(() => RoutePlanner.Plan(BuildGraph(), A, A, new RouteOptions(Strategy.ShortestTime)));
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

    /// <summary>
    /// 步行换乘用的小网络：1路 P→Q，2路 R→S。两条线路没有共同的站，Q 和 R 相距约 300 米（步行约 390 米）。
    /// </summary>
    private static TransitGraph BuildWalkNetwork()
    {
        Stop[] stops =
        {
            new Stop(21, "P", 32.000, 118.700),
            new Stop(22, "Q", 32.010, 118.700),
            new Stop(23, "R", 32.0127, 118.700),
            new Stop(24, "S", 32.050, 118.700),
        };
        Line[] lines =
        {
            new Line(11, "1路", "06:00", "22:00", new int[] { 21, 22 }, new int[] { 6 }),
            new Line(12, "2路", "06:00", "22:00", new int[] { 23, 24 }, new int[] { 9 }),
        };
        return new TransitGraph(lines, new StoredTravelTime(5), stops);
    }

    [Fact]
    public void WalksBetweenNearbyStopsToTransfer()
    {
        Itinerary plan = RoutePlanner.Plan(BuildWalkNetwork(), 21, 24, new RouteOptions(Strategy.ShortestTime))!;

        Assert.Equal(2, plan.Segments.Count);
        Assert.Equal(new List<int> { 21, 22 }, plan.Segments[0].StopIds);
        Assert.Equal(new List<int> { 23, 24 }, plan.Segments[1].StopIds);

        // 第一段之前不用走；第二段之前从 Q 走到 R，约 390 米、5 分钟。
        Assert.Equal(0, plan.Segments[0].WalkMetersBefore);
        Assert.InRange(plan.Segments[1].WalkMetersBefore, 380, 400);
        Assert.Equal(5, plan.Segments[1].WalkMinutesBefore);

        // 总时间：乘车 6 + 9，换乘等车 5，步行 5。
        Assert.Equal(25, plan.TotalMinutes);
        Assert.Equal(1, plan.TransferCount);
    }

    [Fact]
    public void WalkLimitBelowTheGapMakesItUnreachable()
    {
        // 步行上限 300 米，走不到 R，就到不了。
        Assert.Null(RoutePlanner.Plan(BuildWalkNetwork(), 21, 24, new RouteOptions(Strategy.ShortestTime, 300)));
    }

    [Fact]
    public void StartsFromAnyLocationByWalkingToANearbyStop()
    {
        // 起点是 P 南边约 200 米的一个位置（步行约 290 米），终点是 S 站。
        Endpoint from = Endpoint.AtLocation(new GeoPoint(31.998, 118.700));
        Itinerary plan = RoutePlanner.Plan(BuildWalkNetwork(), from, Endpoint.AtStop(24), new RouteOptions(Strategy.ShortestTime, 500))!;

        Assert.Equal(21, plan.Segments[0].StopIds[0]);
        Assert.InRange(plan.Segments[0].WalkMetersBefore, 280, 300);
        Assert.Equal(0, plan.FinalWalkMeters);
    }

    [Fact]
    public void EndsAtAnyLocationByWalkingFromTheLastStop()
    {
        // 终点是 S 北边约 100 米的一个位置。
        Endpoint to = Endpoint.AtLocation(new GeoPoint(32.051, 118.700));
        Itinerary plan = RoutePlanner.Plan(BuildWalkNetwork(), Endpoint.AtStop(21), to, new RouteOptions(Strategy.ShortestTime, 500))!;

        Assert.Equal(24, plan.Segments[plan.Segments.Count - 1].StopIds[^1]);
        Assert.InRange(plan.FinalWalkMeters, 130, 160);
    }

    [Fact]
    public void VeryCloseStopsAreJustAWalk()
    {
        // Q 到 R 只有几百米，直接走过去，不用坐车。
        Itinerary plan = RoutePlanner.Plan(BuildWalkNetwork(), 22, 23, new RouteOptions(Strategy.ShortestTime))!;

        Assert.Empty(plan.Segments);
        Assert.InRange(plan.FinalWalkMeters, 380, 400);
        Assert.Equal(5, plan.TotalMinutes);
        Assert.Equal(0, plan.TransferCount);
    }
}