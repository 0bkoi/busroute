using BusRoute.Core.Model;

namespace BusRoute.Core.Routing;

/// <summary>
/// 算时间用的速度和等车时间。<see cref="StoredTravelTime"/> 按它把距离换算成分钟数。
/// 改了这些值要重新建图（边上的分钟数是建图时算好的），建一次图约 0.1 秒。
/// <para>
/// 数据里存的站间时间都是按 <see cref="StandardBusKmh"/> 从路程估出来的（地铁也一样），
/// 用的时候再按这条线路的交通方式和设置的车速换算。
/// </para>
/// </summary>
public sealed record TravelSpeeds
{
    /// <summary>
    /// 数据里的站间时间是按这个车速估出来的（公里每小时）。
    /// 设置的车速和它不同时，站间时间按比例换算。
    /// </summary>
    public const double StandardBusKmh = Geo.AverageSpeedKmh;

    /// <summary>公交平均车速（公里每小时），包括在站上停靠的时间。</summary>
    public double BusKmh { get; init; } = StandardBusKmh;

    /// <summary>每次上公交平均要等多少分钟。</summary>
    public int BusWaitMinutes { get; init; } = 5;

    /// <summary>地铁平均车速（公里每小时），包括在站上停靠的时间。</summary>
    public double MetroKmh { get; init; } = 35;

    /// <summary>每次坐地铁平均要等多少分钟，包括从地面走到站台的时间。</summary>
    public int MetroWaitMinutes { get; init; } = 4;

    /// <summary>步行速度：每分钟走多少米（80 米约每小时 4.8 公里）。</summary>
    public int WalkMetersPerMinute { get; init; } = 80;
}