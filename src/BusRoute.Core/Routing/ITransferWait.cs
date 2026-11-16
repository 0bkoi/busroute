using BusRoute.Core.Model;

namespace BusRoute.Core.Routing;

/// <summary>
/// 换乘等车时间的计算方式。建图时每条换乘边都向它询问权重，
/// 以后想换一种算法（例如按发车间隔计算），只需新写一个实现。
/// </summary>
public interface ITransferWait
{
    /// <summary>
    /// 计算在某个站换乘到某条线路需要等多少分钟。
    /// </summary>
    /// <param name="stopId">换乘发生的站点编号。</param>
    /// <param name="toLine">要换上去的线路。</param>
    /// <returns>等车分钟数，必须大于 0。</returns>
    int GetWaitMinutes(int stopId, Line toLine);
}