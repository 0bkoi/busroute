using BusRoute.Core.Model;

namespace BusRoute.Core.Routing;

/// <summary>
/// 时间来源：建图时每条边的分钟数都向它询问（乘车、等车、步行）。
/// 两个方法都用“线路”和“站点”做参数，而不是用图里的边，
/// 因为外部的数据来源（时刻表、实时公交接口）只认识线路和站点。
/// 以后想换一种数据来源，只需新写一个实现，建图和最短路算法都不用改。
/// </summary>
public interface ITravelTimeSource
{
    /// <summary>
    /// 取某条线路上相邻两站之间的乘车时间。
    /// </summary>
    /// <param name="line">线路。</param>
    /// <param name="position">出发站是这条线路的第几站（从 0 开始），到达站是它的下一站。</param>
    /// <returns>乘车分钟数，必须大于 0。</returns>
    int GetRideMinutes(Line line, int position);

    /// <summary>
    /// 取在某个站换乘到某条线路需要等车的时间。
    /// </summary>
    /// <param name="stopId">换乘发生的站点编号。</param>
    /// <param name="toLine">要换上去的线路。</param>
    /// <returns>等车分钟数，必须大于 0。</returns>
    int GetWaitMinutes(int stopId, Line toLine);

    /// <summary>
    /// 走一段路要多少分钟。
    /// </summary>
    /// <param name="meters">步行距离（米）。</param>
    /// <returns>步行分钟数，至少为 1。</returns>
    int GetWalkMinutes(int meters);
}