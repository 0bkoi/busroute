namespace BusRoute.Core.Routing;

/// <summary>
/// 边的种类。图里有两类节点：“线路节点”（某条线路上的第几站）和“站点节点”（每个站一个“到站”、一个“出发”），
/// 五种边把它们连起来。
/// </summary>
public enum EdgeKind
{
    /// <summary>乘车：同一条线路上，从这一站坐到下一站。线路节点 → 线路节点。</summary>
    Ride,

    /// <summary>下车：线路节点 → 这个站的“到站”节点。不花时间。</summary>
    Alight,

    /// <summary>原地不走：“到站”节点 → 同一个站的“出发”节点。不花时间。</summary>
    Stay,

    /// <summary>步行：“到站”节点 → 附近另一个站的“出发”节点。花步行的时间。</summary>
    Walk,

    /// <summary>
    /// 上车并坐到下一站：“出发”节点 → 这条线路下一站的线路节点。花等车的时间加上这一站的乘车时间。
    /// 直接连到下一站，是为了不让“上车后不坐、原地下车”变成一条绕开步行规则的路。
    /// </summary>
    Board,
}