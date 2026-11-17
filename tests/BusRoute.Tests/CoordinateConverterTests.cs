using BusRoute.Core.Model;

namespace BusRoute.Tests;

/// <summary>
/// 坐标系转换的测试。
/// </summary>
public class CoordinateConverterTests
{
    [Fact]
    public void KnownPointMatchesPublishedValue()
    {
        // 天安门：WGS-84 (39.90734, 116.39089) 对应 GCJ-02 约 (39.90874, 116.39713)。
        GeoPoint gcj = CoordinateConverter.WgsToGcj(new GeoPoint(39.90734, 116.39089));
        Assert.Equal(39.90874, gcj.Latitude, 4);
        Assert.Equal(116.39713, gcj.Longitude, 4);
    }

    [Fact]
    public void OffsetInNanjingIsAFewHundredMeters()
    {
        GeoPoint gcj = new GeoPoint(32.06, 118.78);
        GeoPoint wgs = CoordinateConverter.GcjToWgs(gcj);
        double km = Geo.DistanceKm(gcj.Latitude, gcj.Longitude, wgs.Latitude, wgs.Longitude);
        Assert.InRange(km, 0.3, 0.8);
    }

    [Fact]
    public void ConvertingThereAndBackReturnsAlmostTheSamePoint()
    {
        GeoPoint original = new GeoPoint(32.1130, 118.9310);
        GeoPoint back = CoordinateConverter.GcjToWgs(CoordinateConverter.WgsToGcj(original));

        // 来回一趟的误差不超过 3 米。
        double km = Geo.DistanceKm(original.Latitude, original.Longitude, back.Latitude, back.Longitude);
        Assert.InRange(km, 0, 0.003);
    }
}