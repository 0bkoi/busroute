using BusRoute.Core.Data;
using BusRoute.Core.Model;

namespace BusRoute.Tests;

/// <summary>
/// 测试 <see cref="AppData"/>：第一次打开数据库时的准备工作。
/// </summary>
public class AppDataTests : IDisposable
{
    /// <summary>每个测试用的临时目录。</summary>
    private readonly string _directory;

    /// <summary>
    /// 为每个测试建一个空的临时目录。
    /// </summary>
    public AppDataTests()
    {
        _directory = Path.Combine(Path.GetTempPath(), "busroute-appdata-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_directory);
    }

    /// <summary>
    /// 测试结束后删除临时目录。
    /// </summary>
    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(_directory, true);
    }

    /// <summary>
    /// 新建数据库时：有默认的两个账号，线路换成附带数据文件里的线路。
    /// </summary>
    [Fact]
    public void NewDatabaseGetsAccountsAndBundledData()
    {
        string bundled = Path.Combine(_directory, "lines.json");
        File.WriteAllText(bundled, """
            { "lines": [ { "name": "1路",
                "stops": [ { "name": "甲站", "lat": 32.0, "lon": 118.7 }, { "name": "乙站", "lat": 32.1, "lon": 118.8 } ],
                "minutesToNext": [ 4 ] } ] }
            """);

        using TransitDatabase database = AppData.OpenDatabase(Path.Combine(_directory, "a.db"), bundled);

        Assert.NotNull(database.CheckLogin(SampleData.AdminName, SampleData.AdminPassword));
        Assert.NotNull(database.CheckLogin(SampleData.UserName, SampleData.UserPassword));
        List<Line> lines = database.GetLines();
        Assert.Single(lines);
        Assert.Equal("1路", lines[0].Name);
    }

    /// <summary>
    /// 再次打开已有的数据库时不再导入，用户做过的修改保留。
    /// </summary>
    [Fact]
    public void ExistingDatabaseIsNotReimported()
    {
        string path = Path.Combine(_directory, "b.db");
        string missing = Path.Combine(_directory, "none.json");
        int sampleCount;
        using (TransitDatabase database = AppData.OpenDatabase(path, missing))
        {
            sampleCount = database.GetLines().Count;
            database.DeleteLine(database.GetLines()[0].Id);
        }

        using TransitDatabase reopened = AppData.OpenDatabase(path, missing);
        Assert.Equal(sampleCount - 1, reopened.GetLines().Count);
    }
}