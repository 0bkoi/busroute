using BusRoute.Core.Data;
using BusRoute.Core.Model;

namespace BusRoute.Tests;

/// <summary>
/// 线路文件导入导出的测试。
/// </summary>
public sealed class LineFileTests : IDisposable
{
    private readonly string _dbPath;
    private readonly string _jsonPath;
    private readonly TransitDatabase _db;

    public LineFileTests()
    {
        string unique = Guid.NewGuid().ToString("N");
        _dbPath = Path.Combine(Path.GetTempPath(), "busroute-test-" + unique + ".db");
        _jsonPath = Path.Combine(Path.GetTempPath(), "busroute-test-" + unique + ".json");
        _db = new TransitDatabase(_dbPath);
    }

    public void Dispose()
    {
        _db.Dispose();
        File.Delete(_dbPath);
        File.Delete(_jsonPath);
    }

    private List<string> StopNames(Line line)
    {
        List<Stop> stops = _db.GetStops();
        List<string> names = new List<string>();
        for (int i = 0; i < line.StopIds.Length; i++)
        {
            names.Add(stops.Find(s => s.Id == line.StopIds[i])!.Name);
        }

        return names;
    }

    [Fact]
    public void ExportThenImportGivesBackTheSameData()
    {
        SampleData.SeedIfEmpty(_db);
        Line before = _db.FindLineByName("D3下行")!;
        List<string> namesBefore = StopNames(before);

        Assert.Equal(8, LineFile.Export(_db, _jsonPath));

        // 导出的文件里汉字是原样写的，没有被转成 \uXXXX。
        Assert.Contains("南邮仙林校区", File.ReadAllText(_jsonPath));

        _db.ClearTransitData();
        ImportResult result = DataImporter.Import(_db, _jsonPath);

        Assert.Equal(8, result.LinesAdded);
        Assert.Equal(25, result.StopsAdded);

        Line after = _db.FindLineByName("D3下行")!;
        Assert.Equal(before.FirstBus, after.FirstBus);
        Assert.Equal(before.LastBus, after.LastBus);
        Assert.Equal(before.MinutesToNext, after.MinutesToNext);
        Assert.Equal(namesBefore, StopNames(after));
        Assert.Equal(32.113, _db.FindStopByName("南邮仙林校区")!.Latitude);
    }

    [Fact]
    public void MetersAreConvertedToMinutesAndDefaultsFilledIn()
    {
        // 3000 米按 18 公里/小时是 10 分钟；100 米不足 1 分钟按 1 分钟算。
        File.WriteAllText(_jsonPath, """
            { "lines": [ { "name": "9路(甲--丙)",
                "stops": [ { "name": "甲", "lat": 32.0, "lon": 118.0 },
                           { "name": "乙", "lat": 32.0, "lon": 118.03 },
                           { "name": "丙", "lat": 32.0, "lon": 118.031 } ],
                "metersToNext": [ 3000, 100 ] } ] }
            """);

        ImportResult result = LineFile.Import(_db, _jsonPath);
        Assert.Equal(1, result.LinesAdded);

        Line line = _db.FindLineByName("9路(甲--丙)")!;
        Assert.Equal(new int[] { 10, 1 }, line.MinutesToNext);
        Assert.Equal(OsmImporter.DefaultFirstBus, line.FirstBus);
        Assert.Equal(OsmImporter.DefaultLastBus, line.LastBus);
    }

    [Fact]
    public void ModeAndColorAreImportedAndExported()
    {
        // 写了 mode 和 color 的是地铁；没写的是公交、没有颜色。导出再导入后不变。
        File.WriteAllText(_jsonPath, """
            { "lines": [ { "name": "地铁1号线(甲--乙)", "mode": "metro", "color": "#01A2E2",
                "stops": [ { "name": "甲(地铁站)", "lat": 32.0, "lon": 118.0 },
                           { "name": "乙(地铁站)", "lat": 32.0, "lon": 118.03 } ] },
                         { "name": "9路(甲--乙)",
                "stops": [ { "name": "甲", "lat": 32.0, "lon": 118.0 },
                           { "name": "乙", "lat": 32.0, "lon": 118.03 } ] } ] }
            """);
        Assert.Equal(2, LineFile.Import(_db, _jsonPath).LinesAdded);

        Line metro = _db.FindLineByName("地铁1号线(甲--乙)")!;
        Line bus = _db.FindLineByName("9路(甲--乙)")!;
        Assert.Equal(TransitMode.Metro, metro.Mode);
        Assert.Equal("#01A2E2", metro.Color);
        Assert.Equal(TransitMode.Bus, bus.Mode);
        Assert.Equal("", bus.Color);

        // 地铁站名字不同，不会和同一位置的公交站合并成一个站。
        Assert.NotEqual(metro.StopIds[0], bus.StopIds[0]);

        LineFile.Export(_db, _jsonPath);
        _db.ClearTransitData();
        LineFile.Import(_db, _jsonPath);
        Assert.Equal(TransitMode.Metro, _db.FindLineByName("地铁1号线(甲--乙)")!.Mode);
        Assert.Equal("#01A2E2", _db.FindLineByName("地铁1号线(甲--乙)")!.Color);
    }

    [Fact]
    public void AdjacentSameNameStopsAreMergedAndTimeIsKept()
    {
        File.WriteAllText(_jsonPath, """
            { "lines": [ { "name": "环线",
                "stops": [ { "name": "甲", "lat": 0, "lon": 0 }, { "name": "乙", "lat": 0, "lon": 0 },
                           { "name": "乙", "lat": 0, "lon": 0 }, { "name": "丙", "lat": 0, "lon": 0 } ],
                "minutesToNext": [ 3, 2, 4 ] } ] }
            """);

        LineFile.Import(_db, _jsonPath);
        Line line = _db.FindLineByName("环线")!;

        // 两个“乙”合并，中间那 2 分钟并入乙到丙这一段。
        Assert.Equal(new List<string> { "甲", "乙", "丙" }, StopNames(line));
        Assert.Equal(new int[] { 3, 6 }, line.MinutesToNext);
    }

    [Fact]
    public void BrokenLinesAreCountedAndSkipped()
    {
        File.WriteAllText(_jsonPath, """
            { "lines": [
                { "name": "只有一站", "stops": [ { "name": "甲", "lat": 0, "lon": 0 } ] },
                { "stops": [ { "name": "甲", "lat": 0, "lon": 0 }, { "name": "乙", "lat": 0, "lon": 0 } ] },
                { "name": "时间为零", "stops": [ { "name": "甲", "lat": 0, "lon": 0 }, { "name": "乙", "lat": 0, "lon": 0 } ],
                  "minutesToNext": [ 0 ] },
                { "name": "好线路", "stops": [ { "name": "甲", "lat": 0, "lon": 0 }, { "name": "乙", "lat": 0, "lon": 0.01 } ] }
            ] }
            """);

        ImportResult result = LineFile.Import(_db, _jsonPath);

        Assert.Equal(1, result.LinesAdded);
        Assert.Equal(3, result.LinesUnusable);
        Assert.NotNull(_db.FindLineByName("好线路"));

        // 再导入一次：好线路已存在，被跳过。
        Assert.Equal(1, LineFile.Import(_db, _jsonPath).LinesAlreadyExist);
    }

    [Fact]
    public void UnknownFormatIsRejected()
    {
        File.WriteAllText(_jsonPath, "{ \"hello\": 1 }");
        Assert.Throws<InvalidDataException>(() => DataImporter.Import(_db, _jsonPath));
        Assert.Throws<InvalidDataException>(() => LineFile.Import(_db, _jsonPath));
    }

    [Fact]
    public void SameNameFarApartBecomesDifferentStops()
    {
        // 两条线路都有一个“周岗”：1路的在北纬 32.0，2路的在北纬 31.0（相距一百多公里）。
        // 3路的“周岗”离 1路的只有一百米左右，是同一个站。
        File.WriteAllText(_jsonPath, """
            { "lines": [
                { "name": "1路", "stops": [ { "name": "甲", "lat": 32.01, "lon": 118.8 }, { "name": "周岗", "lat": 32.0, "lon": 118.8 } ] },
                { "name": "2路", "stops": [ { "name": "周岗", "lat": 31.0, "lon": 118.8 }, { "name": "乙", "lat": 31.01, "lon": 118.8 } ] },
                { "name": "3路", "stops": [ { "name": "周岗", "lat": 32.001, "lon": 118.8 }, { "name": "丙", "lat": 32.02, "lon": 118.8 } ] }
            ] }
            """);

        ImportResult result = LineFile.Import(_db, _jsonPath);
        Assert.Equal(3, result.LinesAdded);

        // 甲、周岗、周岗（2）、乙、丙。
        Assert.Equal(5, result.StopsAdded);
        Stop near = _db.FindStopByName("周岗")!;
        Stop far = _db.FindStopByName("周岗（2）")!;

        Assert.Equal(near.Id, _db.FindLineByName("1路")!.StopIds[1]);
        Assert.Equal(far.Id, _db.FindLineByName("2路")!.StopIds[0]);
        Assert.Equal(near.Id, _db.FindLineByName("3路")!.StopIds[0]);

        // 再导入一次，远处的“周岗”要认出已有的“周岗（2）”，不能再建一个“周岗（3）”。
        _db.DeleteLine(_db.FindLineByName("2路")!.Id);
        ImportResult second = LineFile.Import(_db, _jsonPath);
        Assert.Equal(1, second.LinesAdded);
        Assert.Equal(0, second.StopsAdded);
        Assert.Null(_db.FindStopByName("周岗（3）"));
    }

    [Fact]
    public void PathIsImportedExportedAndOptional()
    {
        File.WriteAllText(_jsonPath, """
            { "lines": [
              { "name": "有形状", "stops": [ {"name":"甲","lat":32.0,"lon":118.7}, {"name":"乙","lat":32.1,"lon":118.8} ],
                "minutesToNext": [5], "path": [ [118.7, 32.0], [118.75, 32.04], [118.8, 32.1] ] },
              { "name": "没形状", "stops": [ {"name":"甲","lat":32.0,"lon":118.7}, {"name":"乙","lat":32.1,"lon":118.8} ],
                "minutesToNext": [5] },
              { "name": "形状写坏了", "stops": [ {"name":"甲","lat":32.0,"lon":118.7}, {"name":"乙","lat":32.1,"lon":118.8} ],
                "minutesToNext": [5], "path": [ [118.7, 32.0], "不是点" ] }
            ] }
            """);

        ImportResult result = LineFile.Import(_db, _jsonPath);

        // 形状写坏的线路照常导入，只是没有形状。
        Assert.Equal(3, result.LinesAdded);
        Line withPath = _db.FindLineByName("有形状")!;
        Assert.Equal(3, withPath.Path.Length);
        Assert.Equal(32.04, withPath.Path[1].Latitude);
        Assert.Equal(118.75, withPath.Path[1].Longitude);
        Assert.Empty(_db.FindLineByName("没形状")!.Path);
        Assert.Empty(_db.FindLineByName("形状写坏了")!.Path);

        // 导出再导入到一个空数据库，形状还在。
        LineFile.Export(_db, _jsonPath);
        _db.ClearTransitData();
        LineFile.Import(_db, _jsonPath);
        Assert.Equal(3, _db.FindLineByName("有形状")!.Path.Length);
        Assert.Empty(_db.FindLineByName("没形状")!.Path);
    }

    [Fact]
    public void EachLineKeepsItsOwnPlatformPositions()
    {
        // 两条线路都经过“换乘站”，但停在相距约 300 米的两个站台。导入后它们是同一个站（才能换乘），
        // 各自却记得自己的站台；导出再导入，站台位置不变。
        File.WriteAllText(_jsonPath, """
            { "lines": [
              { "name": "甲线", "stops": [ { "name": "起点", "lat": 32.000, "lon": 118.700 },
                                         { "name": "换乘站", "lat": 32.0848, "lon": 118.9033 } ], "minutesToNext": [ 5 ] },
              { "name": "乙线", "stops": [ { "name": "换乘站", "lat": 32.0856, "lon": 118.9064 },
                                         { "name": "终点", "lat": 32.090, "lon": 118.950 } ], "minutesToNext": [ 6 ] } ] }
            """);
        LineFile.Import(_db, _jsonPath);

        Line first = _db.FindLineByName("甲线")!;
        Line second = _db.FindLineByName("乙线")!;
        Assert.Equal(first.StopIds[1], second.StopIds[0]);
        Assert.Equal(118.9033, first.StopPoints[1].Longitude);
        Assert.Equal(118.9064, second.StopPoints[0].Longitude);

        string exported = _jsonPath + ".out.json";
        LineFile.Export(_db, exported);
        _db.ClearTransitData();
        LineFile.Import(_db, exported);
        File.Delete(exported);
        Assert.Equal(118.9064, _db.FindLineByName("乙线")!.StopPoints[0].Longitude);
    }
}