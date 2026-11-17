using BusRoute.Core.Model;

namespace BusRoute.Core.Routing;

/// <summary>
/// 乘车方案中的一段：坐同一条线路，从上车站一直坐到下车站。
/// </summary>
public class RideSegment
{
    /// <summary>
    /// 创建一段乘车。
    /// </summary>
    /// <param name="line">乘坐的线路。</param>
    /// <param name="firstStopId">上车站的编号。</param>
    public RideSegment(Line line, int firstStopId)
    {
        Line = line;
        StopIds = new List<int>();
        StopIds.Add(firstStopId);
    }

    /// <summary>乘坐的线路。首末班时间从这里取。</summary>
    public Line Line { get; }

    /// <summary>这一段依次经过的站点编号，第一个是上车站，最后一个是下车站。</summary>
    public List<int> StopIds { get; }

    /// <summary>这一段的乘车分钟数。</summary>
    public int Minutes { get; set; }

    /// <summary>上车之前要走多少米：从起点、或者从上一段的下车站走到这一段的上车站。不用走时是 0。</summary>
    public int WalkMetersBefore { get; set; }

    /// <summary>上车之前要走多少分钟。</summary>
    public int WalkMinutesBefore { get; set; }
}