using BusRoute.Core.Model;

namespace BusRoute.Core.Routing;

/// <summary>
/// 最简单的换乘等车时间：不管在哪个站、换哪条线路，都等固定的分钟数。
/// </summary>
public class FixedTransferWait : ITransferWait
{
    /// <summary>默认的换乘等车分钟数。</summary>
    public const int DefaultMinutes = 5;

    /// <summary>每次换乘固定等待的分钟数。</summary>
    private readonly int _minutes;

    /// <summary>
    /// 创建固定等车时间。
    /// </summary>
    /// <param name="minutes">每次换乘等待的分钟数，必须大于 0。</param>
    /// <exception cref="ArgumentException">分钟数不是正数时抛出。</exception>
    public FixedTransferWait(int minutes = DefaultMinutes)
    {
        if (minutes <= 0)
        {
            throw new ArgumentException("换乘等车时间必须大于 0。", nameof(minutes));
        }

        _minutes = minutes;
    }

    /// <inheritdoc />
    public int GetWaitMinutes(int stopId, Line toLine)
    {
        return _minutes;
    }
}