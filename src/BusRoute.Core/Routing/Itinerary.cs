namespace BusRoute.Core.Routing;

/// <summary>
/// 一个完整的出行方案：由若干段乘车组成，相邻两段之间是一次换乘（可能要走一段路）。
/// 起点、终点离车站近时，开头和结尾也可能要走一段；两个地方很近时，可能一段车都不用坐，只走路。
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

    /// <summary>最后一段下车以后，还要走多少米到终点。不用走时是 0。</summary>
    public int FinalWalkMeters { get; set; }

    /// <summary>最后一段下车以后，还要走多少分钟到终点。</summary>
    public int FinalWalkMinutes { get; set; }

    /// <summary>一共走多少分钟：每段上车前走的，加上最后走的。</summary>
    public int WalkMinutes
    {
        get
        {
            int minutes = FinalWalkMinutes;
            for (int i = 0; i < Segments.Count; i++)
            {
                minutes += Segments[i].WalkMinutesBefore;
            }

            return minutes;
        }
    }

    /// <summary>一共走多少米。</summary>
    public int WalkMeters
    {
        get
        {
            int meters = FinalWalkMeters;
            for (int i = 0; i < Segments.Count; i++)
            {
                meters += Segments[i].WalkMetersBefore;
            }

            return meters;
        }
    }

    /// <summary>预估总耗时：乘车时间、换乘等车时间和步行时间之和。</summary>
    public int TotalMinutes
    {
        get { return RideMinutes + WaitMinutes + WalkMinutes; }
    }

    /// <summary>换乘次数：段数减一；一段车都不坐时是 0。</summary>
    public int TransferCount
    {
        get { return Math.Max(Segments.Count - 1, 0); }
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