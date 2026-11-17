using Avalonia;

namespace AvaloniaKit.Map;

/// <summary>
/// Web 墨卡托投影：把地球表面的经纬度摊平成一个正方形，整个世界是 0 到 1，x 向东，y 向南。
/// 网上的地图（OpenStreetMap、CARTO 等）都用这种投影，自己画的东西用同一种才能和底图对上。
/// <para>
/// “缩放级别”和瓦片地图的说法一致：第 z 级时整个世界的宽度是 256 × 2^z 像素，每大一级放大一倍。
/// </para>
/// </summary>
public static class WebMercator
{
    /// <summary>瓦片的边长，单位像素。第 0 级整个世界就是一张瓦片。</summary>
    public const int TileSize = 256;

    /// <summary>墨卡托投影能表示的最大纬度，再往两极就是无穷远了。</summary>
    private const double MaxLatitude = 85.05112878;

    /// <summary>
    /// 经纬度 → 平面坐标。
    /// </summary>
    /// <param name="latitude">纬度（WGS-84）。</param>
    /// <param name="longitude">经度（WGS-84）。</param>
    /// <returns>0 到 1 之间的平面坐标。</returns>
    public static Point Project(double latitude, double longitude)
    {
        double radians = Math.Clamp(latitude, -MaxLatitude, MaxLatitude) * Math.PI / 180;
        double x = (longitude + 180) / 360;
        double y = (1 - Math.Log(Math.Tan(radians) + 1 / Math.Cos(radians)) / Math.PI) / 2;
        return new Point(x, y);
    }

    /// <summary>
    /// 平面坐标 → 经纬度，是 <see cref="Project"/> 的反运算。
    /// </summary>
    /// <param name="point">0 到 1 之间的平面坐标。</param>
    /// <returns>纬度和经度（WGS-84）。</returns>
    public static (double Latitude, double Longitude) Unproject(Point point)
    {
        double longitude = point.X * 360 - 180;
        double latitude = Math.Atan(Math.Sinh(Math.PI * (1 - 2 * point.Y))) * 180 / Math.PI;
        return (latitude, longitude);
    }

    /// <summary>
    /// 缩放级别 → 比例（整个世界的宽度是多少像素）。
    /// </summary>
    /// <param name="zoom">缩放级别，可以是小数。</param>
    /// <returns>比例。</returns>
    public static double ScaleOfZoom(double zoom)
    {
        return TileSize * Math.Pow(2, zoom);
    }

    /// <summary>
    /// 比例 → 缩放级别，是 <see cref="ScaleOfZoom"/> 的反运算。
    /// </summary>
    /// <param name="scale">比例。</param>
    /// <returns>缩放级别。</returns>
    public static double ZoomOfScale(double scale)
    {
        return Math.Log2(scale / TileSize);
    }
}