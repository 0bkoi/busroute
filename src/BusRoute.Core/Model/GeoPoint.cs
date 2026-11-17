namespace BusRoute.Core.Model;

/// <summary>
/// 地图上的一个点。线路沿道路走过的形状就是一串这样的点。
/// </summary>
public readonly struct GeoPoint
{
    /// <summary>
    /// 创建一个点。
    /// </summary>
    /// <param name="latitude">纬度。</param>
    /// <param name="longitude">经度。</param>
    public GeoPoint(double latitude, double longitude)
    {
        Latitude = latitude;
        Longitude = longitude;
    }

    /// <summary>纬度。</summary>
    public double Latitude { get; }

    /// <summary>经度。</summary>
    public double Longitude { get; }
}