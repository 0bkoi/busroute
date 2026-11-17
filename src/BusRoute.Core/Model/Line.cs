namespace BusRoute.Core.Model;

/// <summary>
/// 一条单方向的公交线路。上行和下行算作两条线路。
/// </summary>
public class Line
{
    /// <summary>
    /// 创建一条线路，并检查数据是否合法。
    /// </summary>
    /// <param name="id">线路编号。</param>
    /// <param name="name">线路名。</param>
    /// <param name="firstBus">首班车时间，格式为“时:分”。</param>
    /// <param name="lastBus">末班车时间，格式为“时:分”。</param>
    /// <param name="stopIds">依次经过的站点编号，至少两站。</param>
    /// <param name="minutesToNext">相邻两站之间的预估分钟数，长度比站点数少一。</param>
    /// <param name="path">线路沿道路走过的形状，只用来画图；没有时可以不给。</param>
    /// <param name="stopPoints">这条线路在每一站实际停靠的站台位置，和站点一一对应；没有时可以不给。</param>
    /// <param name="mode">交通方式，默认是公交。</param>
    /// <param name="color">线路的官方颜色，形如“#01A2E2”；没有时为空字符串。</param>
    /// <exception cref="ArgumentException">站点不足两个、时间个数不对、时间不是正数，或站台位置个数和站点数不同时抛出。</exception>
    public Line(
        int id,
        string name,
        string firstBus,
        string lastBus,
        int[] stopIds,
        int[] minutesToNext,
        GeoPoint[]? path = null,
        GeoPoint[]? stopPoints = null,
        TransitMode mode = TransitMode.Bus,
        string color = "")
    {
        // 一条线路至少要有起点和终点两站。
        if (stopIds.Length < 2)
        {
            throw new ArgumentException("线路至少要有两个站点。", nameof(stopIds));
        }

        // n 个站之间有 n-1 段，每段一个时间。
        if (minutesToNext.Length != stopIds.Length - 1)
        {
            throw new ArgumentException("站间时间的个数必须比站点数少一。", nameof(minutesToNext));
        }

        // 站间时间必须是正数，否则最短路算法的前提不成立。
        for (int i = 0; i < minutesToNext.Length; i++)
        {
            if (minutesToNext[i] <= 0)
            {
                throw new ArgumentException("站间时间必须大于 0。", nameof(minutesToNext));
            }
        }

        // 站台位置要么不给，要么每站一个。
        if (stopPoints != null && stopPoints.Length != 0 && stopPoints.Length != stopIds.Length)
        {
            throw new ArgumentException("站台位置的个数必须和站点数相同。", nameof(stopPoints));
        }

        Id = id;
        Name = name;
        FirstBus = firstBus;
        LastBus = lastBus;
        StopIds = stopIds;
        MinutesToNext = minutesToNext;
        Path = path ?? new GeoPoint[0];
        StopPoints = stopPoints ?? new GeoPoint[0];
        Mode = mode;
        Color = color;
    }

    /// <summary>交通方式：公交还是地铁。</summary>
    public TransitMode Mode { get; }

    /// <summary>线路的官方颜色，形如“#01A2E2”（地铁有，公交一般没有）；没有时为空字符串。</summary>
    public string Color { get; }

    /// <summary>线路编号，在所有线路中唯一。</summary>
    public int Id { get; }

    /// <summary>线路名，例如“D1”。</summary>
    public string Name { get; }

    /// <summary>首班车时间，例如“06:00”。</summary>
    public string FirstBus { get; }

    /// <summary>末班车时间，例如“22:30”。</summary>
    public string LastBus { get; }

    /// <summary>依次经过的站点编号，下标 0 是起点站。</summary>
    public int[] StopIds { get; }

    /// <summary>站间预估时间：MinutesToNext[i] 是第 i 站到第 i+1 站的分钟数。</summary>
    public int[] MinutesToNext { get; }

    /// <summary>
    /// 线路沿道路走过的形状：从起点站到终点站依次经过的一串点。
    /// 只用来在地图上画线，选路算法不用它。手动录入的线路没有形状，这个数组是空的，画图时改为把站点直接连起来。
    /// </summary>
    public GeoPoint[] Path { get; }

    /// <summary>
    /// 这条线路在每一站实际停靠的站台位置：StopPoints[i] 对应 StopIds[i]。
    /// <para>
    /// 为什么站点表里有了位置还要这个：同名而且离得近的站在导入时合并成一个站（换乘就靠这个），
    /// 站点表只记一个代表位置。但一个大站常有好几个站台，不同线路停在不同的路上，可能相距几百米。
    /// 地图上画某条线路时要用它自己的站台，线才接得上。
    /// </para>
    /// 只用来画图，选路算法不用它。手动录入的线路没有站台位置，这个数组是空的，画图时改用站点的位置。
    /// </summary>
    public GeoPoint[] StopPoints { get; }
}