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
}