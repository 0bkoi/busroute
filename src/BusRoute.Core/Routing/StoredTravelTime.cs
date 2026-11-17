using BusRoute.Core.Model;

namespace BusRoute.Core.Routing;

/// <summary>
/// 默认的时间来源：乘车时间用线路里录入的站间时间（按这条线路的交通方式和设置的车速换算），
/// 等车时间按交通方式取设置的值（不管在哪个站），步行按设置的速度算。
/// </summary>
public class StoredTravelTime : ITravelTimeSource
{
    /// <summary>默认的换乘等车分钟数。</summary>
    public const int DefaultWaitMinutes = 5;

    /// <summary>车速、等车时间和步行速度。</summary>
    private readonly TravelSpeeds _speeds;

    /// <summary>
    /// 用默认的速度和等车时间创建。
    /// </summary>
    public StoredTravelTime()
        : this(new TravelSpeeds())
    {
    }

    /// <summary>
    /// 创建时间来源，只指定等车时间，其他用默认值。
    /// </summary>
    /// <param name="waitMinutes">每次上车等待的分钟数，必须大于 0。</param>
    /// <exception cref="ArgumentException">分钟数不是正数时抛出。</exception>
    public StoredTravelTime(int waitMinutes)
        : this(new TravelSpeeds { BusWaitMinutes = waitMinutes })
    {
    }

    /// <summary>
    /// 按给定的速度和等车时间创建时间来源。
    /// </summary>
    /// <param name="speeds">车速、等车时间和步行速度。</param>
    /// <exception cref="ArgumentException">有不是正数的值时抛出。</exception>
    public StoredTravelTime(TravelSpeeds speeds)
    {
        if (speeds.BusWaitMinutes <= 0 || speeds.MetroWaitMinutes <= 0)
        {
            throw new ArgumentException("换乘等车时间必须大于 0。", nameof(speeds));
        }

        if (speeds.BusKmh <= 0 || speeds.MetroKmh <= 0 || speeds.WalkMetersPerMinute <= 0)
        {
            throw new ArgumentException("车速和步行速度必须大于 0。", nameof(speeds));
        }

        _speeds = speeds;
    }

    /// <inheritdoc />
    /// <remarks>录入的时间按标准车速估算，实际车速快一倍，时间就减半；不足一分钟按一分钟算。</remarks>
    public int GetRideMinutes(Line line, int position)
    {
        double speed = line.Mode == TransitMode.Metro ? _speeds.MetroKmh : _speeds.BusKmh;
        double minutes = line.MinutesToNext[position] * TravelSpeeds.StandardBusKmh / speed;
        return Math.Max(1, (int)Math.Round(minutes));
    }

    /// <inheritdoc />
    public int GetWaitMinutes(int stopId, Line toLine)
    {
        return toLine.Mode == TransitMode.Metro ? _speeds.MetroWaitMinutes : _speeds.BusWaitMinutes;
    }

    /// <inheritdoc />
    /// <remarks>不足一分钟按一分钟算。</remarks>
    public int GetWalkMinutes(int meters)
    {
        int speed = _speeds.WalkMetersPerMinute;
        return Math.Max(1, (meters + speed - 1) / speed);
    }
}