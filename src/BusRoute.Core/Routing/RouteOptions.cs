using BusRoute.Core.Model;

namespace BusRoute.Core.Routing;

/// <summary>
/// 一次查询的条件：按哪种策略比较、每段最多走多远，以及由此决定的“走一条边的代价”。
/// <para>
/// 图是所有查询共用的，边上只有分钟数和种类；“怎么算代价”属于每一次查询，所以放在这里，
/// 不放在边上，也不写死在 <see cref="PathFinder"/> 里。PathFinder 只管找代价最小的路。
/// </para>
/// </summary>
public sealed record RouteOptions
{
    /// <summary>默认的步行上限（米）：换乘时、以及起点终点和车站之间，每一段最多走这么远。</summary>
    public const int DefaultMaxWalkMeters = 500;

    /// <summary>
    /// “一个很大的数”。比任何路线的总分钟数都大，
    /// 用来让换乘次数（或站数）优先于时间参与比较。
    /// </summary>
    private const long Big = 1_000_000;

    /// <summary>
    /// 创建查询条件。
    /// </summary>
    /// <param name="strategy">选路策略。</param>
    /// <param name="maxWalkMeters">每一段步行最多走多少米。</param>
    public RouteOptions(Strategy strategy = Strategy.ShortestTime, int maxWalkMeters = DefaultMaxWalkMeters)
    {
        Strategy = strategy;
        MaxWalkMeters = maxWalkMeters;
    }

    /// <summary>选路策略。</summary>
    public Strategy Strategy { get; init; }

    /// <summary>每一段步行最多走多少米。超过的步行边当作没有，所以改它不用重新建图。</summary>
    public int MaxWalkMeters { get; init; }

    /// <summary>能不能坐公交。</summary>
    public bool UseBus { get; init; } = true;

    /// <summary>能不能坐地铁。</summary>
    public bool UseMetro { get; init; } = true;

    /// <summary>
    /// 走一条边的代价。代价 = 分钟数 + 按策略和边的种类加上的附加代价：
    /// <list type="table">
    /// <listheader><term>策略</term><description>附加代价</description></listheader>
    /// <item><term>时间最短</term><description>都不加，代价就是分钟数。</description></item>
    /// <item><term>换乘最少</term><description>上车边加 Big：先比上车次数，次数相同再比分钟数。</description></item>
    /// <item><term>站数最少</term><description>
    /// 坐一站（乘车边）加 Big；走一段（步行边）加 Big；上车边既坐了一站、又上了一次车，加两个 Big。
    /// 走路和上车也要算，否则会为了少坐一站而反复下车走路。
    /// </description></item>
    /// </list>
    /// </summary>
    /// <param name="edge">要走的边。</param>
    /// <param name="cost">代价，越小越好。</param>
    /// <returns>这条边能走返回 true；步行边超过了步行上限、或者上的是不让坐的车，返回 false。</returns>
    public bool TryGetCost(Edge edge, out long cost)
    {
        cost = 0;
        if (edge.Kind == EdgeKind.Walk && edge.Meters > MaxWalkMeters)
        {
            return false;
        }

        // 不让坐的车：只要不上车就坐不了，所以只看上车边。
        if (edge.Kind == EdgeKind.Board && !(edge.Mode == TransitMode.Metro ? UseMetro : UseBus))
        {
            return false;
        }

        long extra = (Strategy, edge.Kind) switch
        {
            (Strategy.FewestTransfers, EdgeKind.Board) => Big,
            (Strategy.FewestStops, EdgeKind.Ride or EdgeKind.Walk) => Big,
            (Strategy.FewestStops, EdgeKind.Board) => 2 * Big,
            _ => 0,
        };

        cost = edge.Minutes + extra;
        return true;
    }
}