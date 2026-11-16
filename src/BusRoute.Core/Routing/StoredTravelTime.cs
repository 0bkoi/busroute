using BusRoute.Core.Model;

namespace BusRoute.Core.Routing;

/// <summary>
/// 默认的时间来源：乘车时间用线路里录入的站间预估时间，
/// 换乘等车时间不管在哪个站、换哪条线路，都用同一个固定值。
/// </summary>
public class StoredTravelTime : ITravelTimeSource
{
    /// <summary>默认的换乘等车分钟数。</summary>
    public const int DefaultWaitMinutes = 5;

    /// <summary>每次换乘固定等待的分钟数。</summary>
    private readonly int _waitMinutes;

    /// <summary>
    /// 创建默认的时间来源。
    /// </summary>
    /// <param name="waitMinutes">每次换乘等待的分钟数，必须大于 0。</param>
    /// <exception cref="ArgumentException">分钟数不是正数时抛出。</exception>
    public StoredTravelTime(int waitMinutes = DefaultWaitMinutes)
    {
        if (waitMinutes <= 0)
        {
            throw new ArgumentException("换乘等车时间必须大于 0。", nameof(waitMinutes));
        }

        _waitMinutes = waitMinutes;
    }

    /// <inheritdoc />
    public int GetRideMinutes(Line line, int position)
    {
        return line.MinutesToNext[position];
    }

    /// <inheritdoc />
    public int GetWaitMinutes(int stopId, Line toLine)
    {
        return _waitMinutes;
    }
}