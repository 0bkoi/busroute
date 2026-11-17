using BusRoute.Core.Data;
using BusRoute.Core.Model;

namespace BusRoute.Tests;

/// <summary>
/// 数据库增删改查的测试。每个测试用一个独立的临时文件，结束后删除。
/// </summary>
public sealed class TransitDatabaseTests : IDisposable
{
    private readonly string _path;
    private TransitDatabase _db;

    public TransitDatabaseTests()
    {
        _path = Path.Combine(Path.GetTempPath(), "busroute-test-" + Guid.NewGuid().ToString("N") + ".db");
        _db = new TransitDatabase(_path);
    }

    public void Dispose()
    {
        _db.Dispose();
        File.Delete(_path);
    }

    /// <summary>加三个站和一条经过它们的线路，返回线路编号。</summary>
    private int AddSampleLine()
    {
        int a = _db.AddStop("A站", 32.0, 118.0);
        int b = _db.AddStop("B站", 32.1, 118.1);
        int c = _db.AddStop("C站", 32.2, 118.2);
        return _db.AddLine("D1", "06:00", "22:30", new int[] { a, b, c }, new int[] { 3, 4 });
    }

    [Fact]
    public void AddedStopCanBeFoundByName()
    {
        int id = _db.AddStop("新街口", 32.04, 118.78);

        Stop? stop = _db.FindStopByName("新街口");
        Assert.NotNull(stop);
        Assert.Equal(id, stop.Id);
        Assert.Equal(118.78, stop.Longitude);
        Assert.Null(_db.FindStopByName("不存在"));
    }

    [Fact]
    public void DuplicateStopNameIsRejected()
    {
        _db.AddStop("新街口", 32.04, 118.78);
        Assert.Throws<InvalidOperationException>(() => _db.AddStop("新街口", 0, 0));
    }

    [Fact]
    public void StopCanBeUpdatedAndDeleted()
    {
        int id = _db.AddStop("旧名", 1, 2);

        Assert.True(_db.UpdateStop(new Stop(id, "新名", 3, 4)));
        Assert.NotNull(_db.FindStopByName("新名"));

        Assert.True(_db.DeleteStop(id));
        Assert.Empty(_db.GetStops());
        Assert.False(_db.DeleteStop(id));
    }

    [Fact]
    public void StopUsedByLineCannotBeDeleted()
    {
        AddSampleLine();
        Stop stop = _db.FindStopByName("B站")!;
        Assert.Throws<InvalidOperationException>(() => _db.DeleteStop(stop.Id));
    }

    [Fact]
    public void AddedLineKeepsStopOrderAndMinutes()
    {
        AddSampleLine();

        Line? line = _db.FindLineByName("D1");
        Assert.NotNull(line);
        Assert.Equal("06:00", line.FirstBus);
        Assert.Equal("22:30", line.LastBus);
        Assert.Equal(3, line.StopIds.Length);
        Assert.Equal(new int[] { 3, 4 }, line.MinutesToNext);
        Assert.Single(_db.GetLines());
    }

    [Fact]
    public void DuplicateLineNameIsRejected()
    {
        int id = AddSampleLine();
        Line line = _db.FindLineByName("D1")!;
        Assert.Throws<InvalidOperationException>(
            () => _db.AddLine("D1", "06:00", "22:00", line.StopIds, line.MinutesToNext));
        Assert.True(id > 0);
    }

    [Fact]
    public void InvalidLineIsRejectedAndNothingIsSaved()
    {
        int a = _db.AddStop("A站", 0, 0);
        Assert.Throws<ArgumentException>(() => _db.AddLine("坏线路", "06:00", "22:00", new int[] { a }, new int[0]));
        Assert.Empty(_db.GetLines());
    }

    [Fact]
    public void LineCanBeUpdated()
    {
        int id = AddSampleLine();
        Line old = _db.FindLineByName("D1")!;

        // 去掉中间一站，改名，改末班时间。
        int[] newStops = new int[] { old.StopIds[0], old.StopIds[2] };
        Assert.True(_db.UpdateLine(new Line(id, "D2", "06:00", "23:00", newStops, new int[] { 9 })));

        Assert.Null(_db.FindLineByName("D1"));
        Line updated = _db.FindLineByName("D2")!;
        Assert.Equal("23:00", updated.LastBus);
        Assert.Equal(newStops, updated.StopIds);
        Assert.Equal(new int[] { 9 }, updated.MinutesToNext);
    }

    [Fact]
    public void DeletingLineFreesItsStops()
    {
        int id = AddSampleLine();
        Stop stop = _db.FindStopByName("B站")!;

        Assert.True(_db.DeleteLine(id));
        Assert.Empty(_db.GetLines());

        // 线路删掉后，站点不再被占用，可以删除。
        Assert.True(_db.DeleteStop(stop.Id));
    }

    [Fact]
    public void DataSurvivesReopeningTheFile()
    {
        AddSampleLine();
        _db.AddUser("admin", "123456", UserRole.Admin);

        // 关掉再打开，相当于退出程序后重新运行。
        _db.Dispose();
        _db = new TransitDatabase(_path);

        Assert.Equal(3, _db.GetStops().Count);
        Assert.NotNull(_db.FindLineByName("D1"));
        Assert.NotNull(_db.CheckLogin("admin", "123456"));
    }

    [Fact]
    public void LoginChecksPassword()
    {
        _db.AddUser("admin", "123456", UserRole.Admin);

        UserAccount? user = _db.CheckLogin("admin", "123456");
        Assert.NotNull(user);
        Assert.Equal(UserRole.Admin, user.Role);

        Assert.Null(_db.CheckLogin("admin", "wrong"));
        Assert.Null(_db.CheckLogin("nobody", "123456"));
    }

    [Fact]
    public void UserCanBeListedUpdatedAndDeleted()
    {
        _db.AddUser("tom", "pw", UserRole.User);
        Assert.Throws<InvalidOperationException>(() => _db.AddUser("tom", "pw2", UserRole.User));

        Assert.True(_db.UpdateUserRole("tom", UserRole.Admin));
        List<UserAccount> users = _db.GetUsers();
        Assert.Single(users);
        Assert.Equal(UserRole.Admin, users[0].Role);

        Assert.True(_db.DeleteUser("tom"));
        Assert.Empty(_db.GetUsers());
        Assert.False(_db.DeleteUser("tom"));
    }

    [Fact]
    public void ModeAndColorAreStoredAndUpdated()
    {
        int a = _db.AddStop("方式站甲", 32.0, 118.7);
        int b = _db.AddStop("方式站乙", 32.1, 118.8);

        int id = _db.AddLine("地铁测试线", "06:00", "22:00", new int[] { a, b }, new int[] { 3 }, mode: TransitMode.Metro, color: "#C5003E");
        Line line = _db.FindLineByName("地铁测试线")!;
        Assert.Equal(TransitMode.Metro, line.Mode);
        Assert.Equal("#C5003E", line.Color);

        Assert.True(_db.UpdateLine(new Line(id, line.Name, "06:00", "22:00", line.StopIds, line.MinutesToNext, mode: TransitMode.Bus)));
        Line changed = _db.GetLines().Find(l => l.Id == id)!;
        Assert.Equal(TransitMode.Bus, changed.Mode);
        Assert.Equal("", changed.Color);
    }

    [Fact]
    public void LineShapeIsStoredUpdatedAndDeletedWithTheLine()
    {
        int a = _db.AddStop("形状站甲", 32.0, 118.7);
        int b = _db.AddStop("形状站乙", 32.1, 118.8);
        GeoPoint[] path = { new GeoPoint(32.0, 118.7), new GeoPoint(32.05, 118.72), new GeoPoint(32.1, 118.8) };

        // 增、查：形状原样读回来，顺序不变。
        int id = _db.AddLine("带形状的线路", "06:00", "22:00", new int[] { a, b }, new int[] { 5 }, path);
        Line line = _db.FindLineByName("带形状的线路")!;
        Assert.Equal(3, line.Path.Length);
        Assert.Equal(32.05, line.Path[1].Latitude);
        Assert.Equal(118.72, line.Path[1].Longitude);
        Assert.Equal(3, _db.GetLines().Find(l => l.Id == id)!.Path.Length);

        // 改：换成两个点的形状。
        GeoPoint[] shorter = { path[0], path[2] };
        Assert.True(_db.UpdateLine(new Line(id, line.Name, "06:00", "22:00", line.StopIds, line.MinutesToNext, shorter)));
        Assert.Equal(2, _db.FindLineByName("带形状的线路")!.Path.Length);

        // 删：删掉线路再建一条同名的不带形状的线路，读回来形状是空的，说明旧的形状没有残留。
        Assert.True(_db.DeleteLine(id));
        _db.AddLine("带形状的线路", "06:00", "22:00", new int[] { a, b }, new int[] { 5 });
        Assert.Empty(_db.FindLineByName("带形状的线路")!.Path);
    }

    [Fact]
    public void StopPointsAreStoredAndReadBack()
    {
        int a = _db.AddStop("站台站甲", 32.0, 118.7);
        int b = _db.AddStop("站台站乙", 32.1, 118.8);

        // 这条线路在乙站停的站台离站点的代表位置有一段距离。
        GeoPoint[] points = { new GeoPoint(32.0, 118.7), new GeoPoint(32.103, 118.804) };
        _db.AddLine("带站台的线路", "06:00", "22:00", new int[] { a, b }, new int[] { 5 }, null, points);
        _db.AddLine("不带站台的线路", "06:00", "22:00", new int[] { b, a }, new int[] { 5 });

        Line withPoints = _db.FindLineByName("带站台的线路")!;
        Assert.Equal(2, withPoints.StopPoints.Length);
        Assert.Equal(32.103, withPoints.StopPoints[1].Latitude);
        Assert.Equal(118.804, withPoints.StopPoints[1].Longitude);
        Assert.Empty(_db.FindLineByName("不带站台的线路")!.StopPoints);
    }

    [Fact]
    public void OldDatabaseGetsStopPointColumns()
    {
        // 模拟旧版本建的库：line_stops 没有 lat、lon 两列，里面已经有一条线路。
        _db.Dispose();
        File.Delete(_path);
        using (Microsoft.Data.Sqlite.SqliteConnection old = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=" + _path))
        {
            old.Open();
            using Microsoft.Data.Sqlite.SqliteCommand command = old.CreateCommand();
            command.CommandText =
                "CREATE TABLE stops (id INTEGER PRIMARY KEY, name TEXT NOT NULL UNIQUE, lat REAL NOT NULL, lon REAL NOT NULL);" +
                "CREATE TABLE lines (id INTEGER PRIMARY KEY, name TEXT NOT NULL UNIQUE, first_bus TEXT NOT NULL, last_bus TEXT NOT NULL);" +
                "CREATE TABLE line_stops (line_id INTEGER NOT NULL, seq INTEGER NOT NULL, stop_id INTEGER NOT NULL, " +
                "minutes_to_next INTEGER, PRIMARY KEY (line_id, seq));" +
                "INSERT INTO stops VALUES (1, '甲', 32.0, 118.7), (2, '乙', 32.1, 118.8);" +
                "INSERT INTO lines VALUES (1, '旧线路', '06:00', '22:00');" +
                "INSERT INTO line_stops VALUES (1, 0, 1, 5), (1, 1, 2, NULL);";
            command.ExecuteNonQuery();
        }

        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

        // 用新版本打开：自动补上两列，旧线路照样能读，只是没有站台位置。
        _db = new TransitDatabase(_path);
        Line line = _db.FindLineByName("旧线路")!;
        Assert.Equal(new int[] { 1, 2 }, line.StopIds);
        Assert.Empty(line.StopPoints);
    }
}