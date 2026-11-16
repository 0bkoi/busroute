namespace BusRoute.Core.Routing;

/// <summary>
/// 一个完整的乘车方案：由一段或多段乘车组成，相邻两段之间是一次换乘。
/// </summary>
public class Itinerary
{
    /// <summary>
    /// 创建一个空方案，之后逐段往里添加。
    /// </summary>
    public Itinerary()
    {
        Segments = new List<RideSegment>();
    }

    /// <summary>依次乘坐的各段。</summary>
    public List<RideSegment> Segments { get; }

    /// <summary>在车上的分钟数之和。</summary>
    public int RideMinutes { get; set; }

    /// <summary>换乘等车的分钟数之和。</summary>
    public int WaitMinutes { get; set; }

    /// <summary>预估总耗时：乘车时间加换乘等车时间。</summary>
    public int TotalMinutes
    {
        get { return RideMinutes + WaitMinutes; }
    }

    /// <summary>换乘次数：段数减一。</summary>
    public int TransferCount
    {
        get { return Segments.Count - 1; }
    }

    /// <summary>一共坐了多少站（上车站不算）。</summary>
    public int StopCount
    {
        get
        {
            int count = 0;
            for (int i = 0; i < Segments.Count; i++)
            {
                count += Segments[i].StopIds.Count - 1;
            }

            return count;
        }
    }
}