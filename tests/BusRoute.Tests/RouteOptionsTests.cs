using BusRoute.Core.Model;
using BusRoute.Core.Routing;

using Xunit;

namespace BusRoute.Tests;

/// <summary>
/// 测试查询条件里的代价规则：每种策略对每种边加多少附加代价。
/// </summary>
public class RouteOptionsTests
{
    /// <summary>附加代价的单位，和 RouteOptions 里的 Big 相同。</summary>
    private const long Big = 1_000_000;

    /// <summary>
    /// 每种策略、每种边的代价都和文档里的表一致（边的分钟数都取 3）。
    /// </summary>
    /// <param name="strategy">策略。</param>
    /// <param name="kind">边的种类。</param>
    /// <param name="bigs">应该加几个 Big。</param>
    [Theory]
    [InlineData(Strategy.ShortestTime, EdgeKind.Ride, 0)]
    [InlineData(Strategy.ShortestTime, EdgeKind.Board, 0)]
    [InlineData(Strategy.ShortestTime, EdgeKind.Walk, 0)]
    [InlineData(Strategy.FewestTransfers, EdgeKind.Ride, 0)]
    [InlineData(Strategy.FewestTransfers, EdgeKind.Board, 1)]
    [InlineData(Strategy.FewestTransfers, EdgeKind.Walk, 0)]
    [InlineData(Strategy.FewestStops, EdgeKind.Ride, 1)]
    [InlineData(Strategy.FewestStops, EdgeKind.Board, 2)]
    [InlineData(Strategy.FewestStops, EdgeKind.Walk, 1)]
    [InlineData(Strategy.FewestStops, EdgeKind.Alight, 0)]
    [InlineData(Strategy.FewestStops, EdgeKind.Stay, 0)]
    public void CostIsMinutesPlusExtra(Strategy strategy, EdgeKind kind, int bigs)
    {
        RouteOptions options = new RouteOptions(strategy);
        Edge edge = new Edge(0, 3, kind, kind == EdgeKind.Walk ? 200 : 0);

        Assert.True(options.TryGetCost(edge, out long cost));
        Assert.Equal(3 + (bigs * Big), cost);
    }

    /// <summary>
    /// 超过步行上限的步行边不能走。
    /// </summary>
    [Fact]
    public void WalkBeyondLimitIsNotAllowed()
    {
        RouteOptions options = new RouteOptions(Strategy.ShortestTime, 300);

        Assert.True(options.TryGetCost(new Edge(0, 4, EdgeKind.Walk, 300), out _));
        Assert.False(options.TryGetCost(new Edge(0, 5, EdgeKind.Walk, 301), out _));
    }

    /// <summary>
    /// 不让坐的车：上车边不能走；乘车边不受影响（不上车就坐不到）。
    /// </summary>
    [Fact]
    public void DisallowedModeCannotBeBoarded()
    {
        Edge metroBoard = new Edge(0, 5, EdgeKind.Board, 0, TransitMode.Metro);
        Edge busBoard = new Edge(0, 5, EdgeKind.Board, 0, TransitMode.Bus);

        RouteOptions busOnly = new RouteOptions { UseMetro = false };
        Assert.False(busOnly.TryGetCost(metroBoard, out _));
        Assert.True(busOnly.TryGetCost(busBoard, out _));
        Assert.True(busOnly.TryGetCost(new Edge(0, 2, EdgeKind.Ride), out _));

        RouteOptions metroOnly = new RouteOptions { UseBus = false };
        Assert.True(metroOnly.TryGetCost(metroBoard, out _));
        Assert.False(metroOnly.TryGetCost(busBoard, out _));
    }

    /// <summary>
    /// 用 with 换策略时，步行上限保持不变。
    /// </summary>
    [Fact]
    public void WithKeepsOtherSettings()
    {
        RouteOptions options = new RouteOptions(Strategy.ShortestTime, 800);
        RouteOptions changed = options with { Strategy = Strategy.FewestStops };

        Assert.Equal(Strategy.FewestStops, changed.Strategy);
        Assert.Equal(800, changed.MaxWalkMeters);
    }
}