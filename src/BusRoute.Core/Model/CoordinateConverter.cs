namespace BusRoute.Core.Model;

/// <summary>
/// 坐标系转换。国内的地图（高德等）用的是 GCJ-02 坐标，俗称“火星坐标”，
/// 它在国际通用的 WGS-84 坐标上加了一个随位置变化的偏移，在南京大约偏 500 米。
/// 我们的数据来自高德，底图来自 OpenStreetMap（WGS-84），不转换的话线路会整体错开几条街。
/// 下面的偏移公式是公开流传的通用算法，各种开源地图库用的都是它。
/// </summary>
public static class CoordinateConverter
{
    /// <summary>公式里用的椭球长半轴，单位米。</summary>
    private const double EarthAxis = 6378245.0;

    /// <summary>公式里用的椭球偏心率的平方。</summary>
    private const double Eccentricity = 0.00669342162296594323;

    /// <summary>
    /// WGS-84 → GCJ-02：给国际通用坐标加上偏移。
    /// </summary>
    /// <param name="point">WGS-84 坐标。</param>
    /// <returns>GCJ-02 坐标。</returns>
    public static GeoPoint WgsToGcj(GeoPoint point)
    {
        GeoPoint offset = Offset(point.Latitude, point.Longitude);
        return new GeoPoint(point.Latitude + offset.Latitude, point.Longitude + offset.Longitude);
    }

    /// <summary>
    /// GCJ-02 → WGS-84：去掉偏移。偏移量本来应该按 WGS-84 坐标来算，这里手上只有 GCJ-02 坐标，
    /// 就用它代替。两者只差几百米，而偏移量在这么短的距离内几乎不变，所以误差只有一两米，画图足够。
    /// </summary>
    /// <param name="point">GCJ-02 坐标。</param>
    /// <returns>WGS-84 坐标（近似）。</returns>
    public static GeoPoint GcjToWgs(GeoPoint point)
    {
        GeoPoint offset = Offset(point.Latitude, point.Longitude);
        return new GeoPoint(point.Latitude - offset.Latitude, point.Longitude - offset.Longitude);
    }

    /// <summary>
    /// 计算某个位置上 GCJ-02 相对 WGS-84 的偏移量。
    /// </summary>
    /// <param name="latitude">纬度。</param>
    /// <param name="longitude">经度。</param>
    /// <returns>偏移量，纬度和经度方向各多少度。</returns>
    private static GeoPoint Offset(double latitude, double longitude)
    {
        double x = longitude - 105.0;
        double y = latitude - 35.0;

        // 第一步：按公式算出以“米”为单位的偏移。
        double northMeters = -100.0 + 2.0 * x + 3.0 * y + 0.2 * y * y + 0.1 * x * y + 0.2 * Math.Sqrt(Math.Abs(x));
        northMeters += (20.0 * Math.Sin(6.0 * x * Math.PI) + 20.0 * Math.Sin(2.0 * x * Math.PI)) * 2.0 / 3.0;
        northMeters += (20.0 * Math.Sin(y * Math.PI) + 40.0 * Math.Sin(y / 3.0 * Math.PI)) * 2.0 / 3.0;
        northMeters += (160.0 * Math.Sin(y / 12.0 * Math.PI) + 320.0 * Math.Sin(y * Math.PI / 30.0)) * 2.0 / 3.0;

        double eastMeters = 300.0 + x + 2.0 * y + 0.1 * x * x + 0.1 * x * y + 0.1 * Math.Sqrt(Math.Abs(x));
        eastMeters += (20.0 * Math.Sin(6.0 * x * Math.PI) + 20.0 * Math.Sin(2.0 * x * Math.PI)) * 2.0 / 3.0;
        eastMeters += (20.0 * Math.Sin(x * Math.PI) + 40.0 * Math.Sin(x / 3.0 * Math.PI)) * 2.0 / 3.0;
        eastMeters += (150.0 * Math.Sin(x / 12.0 * Math.PI) + 300.0 * Math.Sin(x / 30.0 * Math.PI)) * 2.0 / 3.0;

        // 第二步：把米换成度。1 度对应多少米和所在的纬度有关。
        double latitudeRadians = latitude / 180.0 * Math.PI;
        double magic = 1 - Eccentricity * Math.Sin(latitudeRadians) * Math.Sin(latitudeRadians);
        double sqrtMagic = Math.Sqrt(magic);
        double latitudeOffset = northMeters * 180.0 / (EarthAxis * (1 - Eccentricity) / (magic * sqrtMagic) * Math.PI);
        double longitudeOffset = eastMeters * 180.0 / (EarthAxis / sqrtMagic * Math.Cos(latitudeRadians) * Math.PI);
        return new GeoPoint(latitudeOffset, longitudeOffset);
    }
}