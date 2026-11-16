using System.Text.Json;

using BusRoute.Core;
using BusRoute.Core.Data;
using BusRoute.Core.Model;
using BusRoute.Core.Routing;

namespace BusRoute.Tests;

/// <summary>
/// OpenStreetMap 导入的测试。小样本是手写的，覆盖新旧两种格式和各种脏数据。
/// </summary>
public sealed class OsmImporterTests : IDisposable
{
    /// <summary>
    /// 手写的小样本：
    /// 关系 100（新格式）：甲、乙（停车位置和站台两个同名节点）、丙，带运营时间；名字很长，应改用编号。
    /// 关系 200（旧格式）：共用站 丙，去程站 丁，回程站 戊，共用站 己。
    /// 关系 300：只有一个有名字的站，不可用。
    /// 节点 9 没有名字，应被忽略。
    /// </summary>
    private const string Sample = """
        {
          "version": 0.6,
          "elements": [
            { "type": "relation", "id": 100,
              "tags": { "type": "route", "route": "bus", "name": "南京公交1路: 甲=>丙", "ref": "1", "opening_hours": "05:30-23:00" },
              "members": [
                { "type": "way", "ref": 777, "role": "" },
                { "type": "node", "ref": 1, "role": "stop" },
                { "type": "node", "ref": 2, "role": "stop" },
                { "type": "node", "ref": 3, "role": "platform" },
                { "type": "node", "ref": 9, "role": "stop" },
                { "type": "node", "ref": 4, "role": "stop" } ] },
            { "type": "relation", "id": 200,
              "tags": { "type": "route", "route": "bus", "ref": "2", "opening_hours": "节假日" },
              "members": [
                { "type": "node", "ref": 4, "role": "" },
                { "type": "node", "ref": 5, "role": "forward_stop" },
                { "type": "node", "ref": 6, "role": "backward_stop" },
                { "type": "node", "ref": 7, "role": "" } ] },
            { "type": "relation", "id": 300,
              "tags": { "type": "route", "route": "bus", "name": "南京公交3路: 甲=>乙", "ref": "3" },
              "members": [ { "type": "node", "ref": 1, "role": "stop" } ] },
            { "type": "node", "id": 1, "lat": 32.000, "lon": 118.000, "tags": { "name": "甲" } },
            { "type": "node", "id": 2, "lat": 32.000, "lon": 118.010, "tags": { "name": "乙" } },
            { "type": "node", "id": 3, "lat": 32.000, "lon": 118.0101, "tags": { "name": "乙" } },
            { "type": "node", "id": 4, "lat": 32.000, "lon": 118.020, "tags": { "name": "丙" } },
            { "type": "node", "id": 5, "lat": 32.010, "lon": 118.020, "tags": { "name": "丁" } },
            { "type": "node", "id": 6, "lat": 32.010, "lon": 118.021, "tags": { "name": "戊" } },
            { "type": "node", "id": 7, "lat": 32.020, "lon": 118.020, "tags": { "name": "己" } },
            { "type": "node", "id": 9, "lat": 32.000, "lon": 118.015 }
          ]
        }
        """;

    private readonly string _dbPath;
    private readonly string _jsonPath;
    private readonly TransitDatabase _db;

    public OsmImporterTests()
    {
        string unique = Guid.NewGuid().ToString("N");
        _dbPath = Path.Combine(Path.GetTempPath(), "busroute-test-" + unique + ".db");
        _jsonPath = Path.Combine(Path.GetTempPath(), "busroute-test-" + unique + ".json");
        File.WriteAllText(_jsonPath, Sample);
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
        TransitService service = new TransitService(_db, new StoredTravelTime());
        List<string> names = new List<string>();
        for (int i = 0; i < line.StopIds.Length; i++)
        {
            names.Add(service.GetStopName(line.StopIds[i]));
        }

        return names;
    }

    [Fact]
    public void CountsAreReported()
    {
        ImportResult result = OsmImporter.Import(_db, _jsonPath);

        // 1路一条，2路去程回程各一条；3路不可用。
        Assert.Equal(3, result.LinesAdded);
        Assert.Equal(1, result.LinesUnusable);
        Assert.Equal(0, result.LinesAlreadyExist);

        // 甲 乙 丙 丁 戊 己，同名的乙只算一个，没名字的节点不算。
        Assert.Equal(6, result.StopsAdded);
    }

    [Fact]
    public void NewFormatBecomesOneLineWithDuplicatesCollapsed()
    {
        OsmImporter.Import(_db, _jsonPath);

        Line? line = _db.FindLineByName("1路（甲→丙）");
        Assert.NotNull(line);
        Assert.Equal(new List<string> { "甲", "乙", "丙" }, StopNames(line));
        Assert.Equal("05:30", line.FirstBus);
        Assert.Equal("23:00", line.LastBus);
    }

    [Fact]
    public void OldFormatIsSplitIntoTwoDirections()
    {
        OsmImporter.Import(_db, _jsonPath);

        // 去程经过共用站和去程站；回程经过共用站和回程站，顺序倒过来。
        Line? forward = _db.FindLineByName("2路（丙→己）");
        Line? backward = _db.FindLineByName("2路（己→丙）");
        Assert.NotNull(forward);
        Assert.NotNull(backward);
        Assert.Equal(new List<string> { "丙", "丁", "己" }, StopNames(forward));
        Assert.Equal(new List<string> { "己", "戊", "丙" }, StopNames(backward));

        // “节假日”不是时间范围，用默认首末班。
        Assert.Equal(OsmImporter.DefaultFirstBus, forward.FirstBus);
        Assert.Equal(OsmImporter.DefaultLastBus, forward.LastBus);
    }

    [Fact]
    public void MinutesAreEstimatedFromDistance()
    {
        OsmImporter.Import(_db, _jsonPath);
        Line line = _db.FindLineByName("1路（甲→丙）")!;

        // 甲到乙经度差 0.01 度，在北纬 32 度约 0.94 公里；乘 1.3 再除以 18 公里/小时，约 4.1 分钟，向上取整为 5。
        Assert.Equal(5, line.MinutesToNext[0]);
        Assert.Equal(5, Geo.EstimateMinutes(32.0, 118.0, 32.0, 118.01));
        Assert.InRange(Geo.DistanceKm(32.0, 118.0, 32.0, 118.01), 0.93, 0.95);

        // 两个点重合时也至少算 1 分钟。
        Assert.Equal(1, Geo.EstimateMinutes(32.0, 118.0, 32.0, 118.0));
    }

    [Fact]
    public void ImportingTwiceAddsNothingNew()
    {
        OsmImporter.Import(_db, _jsonPath);
        ImportResult second = OsmImporter.Import(_db, _jsonPath);

        Assert.Equal(0, second.LinesAdded);
        Assert.Equal(0, second.StopsAdded);
        Assert.Equal(3, second.LinesAlreadyExist);
        Assert.Equal(3, _db.GetLines().Count);
    }

    [Fact]
    public void ImportedLinesCanBeRouted()
    {
        OsmImporter.Import(_db, _jsonPath);
        TransitService service = new TransitService(_db, new StoredTravelTime());

        // 甲到己没有直达：1路坐到丙，换 2路去程。
        int from = _db.FindStopByName("甲")!.Id;
        int to = _db.FindStopByName("己")!.Id;
        Itinerary? plan = service.Plan(from, to, Strategy.ShortestTime);

        Assert.NotNull(plan);
        Assert.Equal(1, plan.TransferCount);
    }

    [Fact]
    public void BadFilesAreRejected()
    {
        Assert.Throws<FileNotFoundException>(() => OsmImporter.Import(_db, _jsonPath + ".missing"));

        File.WriteAllText(_jsonPath, "这不是 JSON");
        Assert.ThrowsAny<JsonException>(() => OsmImporter.Import(_db, _jsonPath));

        File.WriteAllText(_jsonPath, "{ \"hello\": 1 }");
        Assert.Throws<InvalidDataException>(() => OsmImporter.Import(_db, _jsonPath));
    }

    [Fact]
    public void ClearRemovesLinesAndStopsButKeepsUsers()
    {
        OsmImporter.Import(_db, _jsonPath);
        _db.AddUser("admin", "pw", UserRole.Admin);

        _db.ClearTransitData();

        Assert.Empty(_db.GetLines());
        Assert.Empty(_db.GetStops());
        Assert.Single(_db.GetUsers());
    }

    /// <summary>从测试程序所在目录往上找，直到找到仓库里的 data 目录。</summary>
    private static string FindRealDataFile()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir != null)
        {
            string candidate = Path.Combine(dir, "data", "nanjing-bus.json");
            if (File.Exists(candidate))
            {
                return candidate;
            }

            dir = Path.GetDirectoryName(dir);
        }

        throw new FileNotFoundException("找不到 data/nanjing-bus.json。");
    }

    [Fact]
    public void RealNanjingDataImportsAndRoutes()
    {
        ImportResult result = OsmImporter.Import(_db, FindRealDataFile());
        Assert.True(result.LinesAdded > 150);
        Assert.True(result.StopsAdded > 1000);

        // 每条导入的线路都通过了 Line 的合法性检查；再抽查一次真实的换乘查询。
        TransitService service = new TransitService(_db, new StoredTravelTime());
        Stop? from = _db.FindStopByName("南京邮电大学");
        Stop? to = _db.FindStopByName("夫子庙");
        Assert.NotNull(from);
        Assert.NotNull(to);

        Itinerary? plan = service.Plan(from.Id, to.Id, Strategy.ShortestTime);
        Assert.NotNull(plan);
        Assert.True(plan.TotalMinutes > 0);
    }
}