namespace BusRoute.Core.Routing;

/// <summary>
/// 选路策略：决定“最优”是按什么标准比较。具体怎么算代价见 <see cref="RouteOptions.TryGetCost"/>。
/// </summary>
public enum Strategy
{
    /// <summary>总耗时最短（乘车时间加换乘等车时间）。</summary>
    ShortestTime,

    /// <summary>换乘次数最少；次数相同时选耗时短的。</summary>
    FewestTransfers,

    /// <summary>站数最少：坐一站算一站，走一段、上一次车也各算一站；站数相同时选耗时短的。</summary>
    FewestStops,
}