namespace BusRoute.Core.Model;

/// <summary>
/// 地理计算：由经纬度算距离，由距离估算公交行驶时间。
/// </summary>
public static class Geo
{
    /// <summary>地球半径，单位公里。</summary>
    private const double EarthRadiusKm = 6371.0;

    /// <summary>估算时使用的公交平均车速，单位公里每小时（含停站和等红灯）。</summary>
    public const double AverageSpeedKmh = 18.0;

    /// <summary>绕路系数：道路实际长度大约是两点直线距离的多少倍。</summary>
    public const double DetourFactor = 1.3;

    /// <summary>
    /// 用半正矢公式计算地球表面两点之间的直线距离。
    /// </summary>
    /// <param name="lat1">第一个点的纬度（度）。</param>
    /// <param name="lon1">第一个点的经度（度）。</param>
    /// <param name="lat2">第二个点的纬度（度）。</param>
    /// <param name="lon2">第二个点的经度（度）。</param>
    /// <returns>距离，单位公里。</returns>
    public static double DistanceKm(double lat1, double lon1, double lat2, double lon2)
    {
        // 三角函数用弧度，先把“度”换成“弧度”。
        double toRadians = Math.PI / 180.0;
        double dLat = (lat2 - lat1) * toRadians;
        double dLon = (lon2 - lon1) * toRadians;

        double a = (Math.Sin(dLat / 2) * Math.Sin(dLat / 2))
            + (Math.Cos(lat1 * toRadians) * Math.Cos(lat2 * toRadians) * Math.Sin(dLon / 2) * Math.Sin(dLon / 2));

        return EarthRadiusKm * 2 * Math.Asin(Math.Sqrt(a));
    }

    /// <summary>
    /// 由两站的经纬度估算公交行驶时间：直线距离乘绕路系数，除以平均车速。
    /// 没有录入站间时间的数据（例如从 OpenStreetMap 导入的）用它补上。
    /// </summary>
    /// <param name="lat1">出发站的纬度。</param>
    /// <param name="lon1">出发站的经度。</param>
    /// <param name="lat2">到达站的纬度。</param>
    /// <param name="lon2">到达站的经度。</param>
    /// <returns>预估分钟数，向上取整，最少为 1。</returns>
    public static int EstimateMinutes(double lat1, double lon1, double lat2, double lon2)
    {
        double meters = DistanceKm(lat1, lon1, lat2, lon2) * DetourFactor * 1000.0;
        return MinutesFromMeters(meters);
    }

    /// <summary>
    /// 由沿道路的实际路程估算公交行驶时间：路程除以平均车速。
    /// </summary>
    /// <param name="meters">两站之间沿道路的路程，单位米。</param>
    /// <returns>预估分钟数，向上取整，最少为 1。</returns>
    public static int MinutesFromMeters(double meters)
    {
        int minutes = (int)Math.Ceiling(meters / 1000.0 / AverageSpeedKmh * 60.0);
        return minutes < 1 ? 1 : minutes;
    }
}