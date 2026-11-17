namespace BusRoute.Core.Model;

/// <summary>
/// 交通方式。决定车速、等车时间，以及规划时能不能坐（见 RouteOptions）。
/// </summary>
public enum TransitMode
{
    /// <summary>公交。</summary>
    Bus,

    /// <summary>地铁（包括市域快线，如 S1 号线）。</summary>
    Metro,
}