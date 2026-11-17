using BusRoute.Core.Model;

namespace BusRoute.Core.Routing;

/// <summary>
/// 查询的起点或终点：可以是一个站点，也可以是地图上的任意一个位置。
/// 用 <see cref="AtStop"/> 或 <see cref="AtLocation"/> 创建。
/// </summary>
public sealed class Endpoint
{
    /// <summary>
    /// 创建起点或终点。
    /// </summary>
    /// <param name="stopId">站点编号；是位置时为 -1。</param>
    /// <param name="location">位置；是站点时为 null。</param>
    private Endpoint(int stopId, GeoPoint? location)
    {
        StopId = stopId;
        Location = location;
    }

    /// <summary>站点编号；是位置时为 -1。</summary>
    public int StopId { get; }

    /// <summary>位置（GCJ-02 经纬度，和数据一致）；是站点时为 null。</summary>
    public GeoPoint? Location { get; }

    /// <summary>是不是站点。</summary>
    public bool IsStop
    {
        get { return StopId >= 0; }
    }

    /// <summary>
    /// 以一个站点作为起点或终点。
    /// </summary>
    /// <param name="stopId">站点编号。</param>
    /// <returns>起点或终点。</returns>
    public static Endpoint AtStop(int stopId)
    {
        return new Endpoint(stopId, null);
    }

    /// <summary>
    /// 以地图上的一个位置作为起点或终点。查询时先步行到附近的站。
    /// </summary>
    /// <param name="location">位置（GCJ-02 经纬度）。</param>
    /// <returns>起点或终点。</returns>
    public static Endpoint AtLocation(GeoPoint location)
    {
        return new Endpoint(-1, location);
    }
}