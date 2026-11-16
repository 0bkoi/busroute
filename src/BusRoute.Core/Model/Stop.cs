namespace BusRoute.Core.Model;

/// <summary>
/// 公交站点。同名的站点视为同一个站，换乘只在同一个站内发生。
/// </summary>
public class Stop
{
    /// <summary>
    /// 创建一个站点。
    /// </summary>
    /// <param name="id">站点编号。</param>
    /// <param name="name">站名。</param>
    /// <param name="latitude">纬度。</param>
    /// <param name="longitude">经度。</param>
    public Stop(int id, string name, double latitude, double longitude)
    {
        Id = id;
        Name = name;
        Latitude = latitude;
        Longitude = longitude;
    }

    /// <summary>站点编号，在所有站点中唯一。</summary>
    public int Id { get; }

    /// <summary>站名，例如“新街口”。</summary>
    public string Name { get; }

    /// <summary>纬度，画图和估算站间时间时使用。</summary>
    public double Latitude { get; }

    /// <summary>经度，画图和估算站间时间时使用。</summary>
    public double Longitude { get; }
}