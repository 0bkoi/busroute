using BusRoute.Core;
using BusRoute.Core.Data;
using BusRoute.Core.Model;
using BusRoute.Core.Routing;

namespace BusRoute.Tests;

/// <summary>
/// 用示例数据对整个 Core 做端到端测试：数据库、建图、选路、整理方案一起跑。
/// </summary>
public sealed class TransitServiceTests : IDisposable
{
    private readonly string _path;
    private readonly TransitDatabase _db;
    private readonly TransitService _service;

    public TransitServiceTests()
    {
        _path = Path.Combine(Path.GetTempPath(), "busroute-test-" + Guid.NewGuid().ToString("N") + ".db");
        _db = new TransitDatabase(_path);
        SampleData.SeedIfEmpty(_db);
        _service = new TransitService(_db, new StoredTravelTime(5));
    }

    public void Dispose()
    {
        _db.Dispose();
        File.Delete(_path);
    }

    private int Id(string stopName)
    {
        return _db.FindStopByName(stopName)!.Id;
    }

    [Fact]
    public void SeedCreatesAccountsAndLinesOnlyOnce()
    {
        int lineCount = _service.Lines.Length;
        Assert.Equal(8, lineCount);
        Assert.NotNull(_db.CheckLogin(SampleData.AdminName, SampleData.AdminPassword));

        // 再调用一次不应重复写入。
        SampleData.SeedIfEmpty(_db);
        Assert.Equal(lineCount, _db.GetLines().Count);
        Assert.Equal(2, _db.GetUsers().Count);

        // 管理员清空线路后再启动，示例线路不应该又被加回来。
        _db.ClearTransitData();
        SampleData.SeedIfEmpty(_db);
        Assert.Empty(_db.GetLines());
    }

    [Fact]
    public void DirectTripNeedsNoTransfer()
    {
        Itinerary? plan = _service.Plan(Id("南邮仙林校区"), Id("新街口"), Strategy.ShortestTime);

        Assert.NotNull(plan);
        Assert.Equal(0, plan.TransferCount);
        Assert.Equal("D1上行", plan.Segments[0].Line.Name);
        Assert.Equal(34, plan.TotalMinutes);
        Assert.Single(_service.FindDirectLines(Id("南邮仙林校区"), Id("新街口")));
    }

    [Fact]
    public void TripWithoutDirectLineGetsTransferPlan()
    {
        int from = Id("南邮仙林校区");
        int to = Id("南京南站");

        Assert.Empty(_service.FindDirectLines(from, to));

        Itinerary? plan = _service.Plan(from, to, Strategy.ShortestTime);
        Assert.NotNull(plan);
        Assert.Equal(1, plan.TransferCount);

        // D1 坐到大行宫（32 分钟），等 5 分钟，换 D3 到南京南站（14 分钟）。
        Assert.Equal("大行宫", _service.GetStopName(plan.Segments[1].StopIds[0]));
        Assert.Equal(51, plan.TotalMinutes);
    }

    [Fact]
    public void StrategiesCanDisagree()
    {
        int from = Id("南邮仙林校区");
        int to = Id("鼓楼");

        // 站数最少：仙林中心换 D4，4 站；时间最短的方案站数更多。
        Itinerary fewestStops = _service.Plan(from, to, Strategy.FewestStops)!;
        Itinerary shortest = _service.Plan(from, to, Strategy.ShortestTime)!;

        Assert.Equal(4, fewestStops.StopCount);
        Assert.True(shortest.TotalMinutes <= fewestStops.TotalMinutes);
        Assert.True(shortest.StopCount >= fewestStops.StopCount);
    }

    [Fact]
    public void ReloadPicksUpDatabaseChanges()
    {
        Line line = _db.FindLineByName("D4上行")!;
        _db.DeleteLine(line.Id);
        Assert.Equal(8, _service.Lines.Length);

        _service.Reload();
        Assert.Equal(7, _service.Lines.Length);
    }

    [Fact]
    public void KeywordSearchFindsStopsAndLines()
    {
        Assert.Equal(2, _service.FindLines("D1").Count);
        Assert.Equal("南京站", _service.FindStops("南京站")[0].Name);
        Assert.Equal(2, _service.FindStops("南京").Count);
        Assert.Empty(_service.FindStops("不存在的站"));
        Assert.StartsWith("未知站点", _service.GetStopName(99999));
    }

    [Fact]
    public void StopSearchIsFuzzyAndRanked()
    {
        // “南站”：没有完全相同或开头匹配的，“南京南站”连续包含，排第一；
        // “南京站”是隔字匹配（南…站），排在后面。
        List<Stop> result = _service.FindStops("南站");
        Assert.Equal("南京南站", result[0].Name);
        Assert.Contains(result, s => s.Name == "南京站");

        // “仙校”两个字不相邻，只能靠隔字匹配找到“南邮仙林校区”。
        Assert.Equal("南邮仙林校区", _service.FindStops("仙校")[0].Name);

        // 完全相同的排在开头匹配的前面（同一档里名字短的在前）。
        _db.AddStop("仙林", 0, 0);
        _service.Reload();
        Assert.Equal("仙林", _service.FindStops("仙林")[0].Name);
        Assert.Equal("仙林中心", _service.FindStops("仙林")[1].Name);
    }

    [Fact]
    public void PlanAllMergesIdenticalPlansAndKeepsLabels()
    {
        // 三种策略的名字都要出现在标签里：算出相同方案的策略合并到同一个标签，一个都不能丢。
        List<PlanOption> direct = _service.PlanAll(Id("南邮仙林校区"), Id("新街口"));
        string allLabels = "";
        for (int i = 0; i < direct.Count; i++)
        {
            allLabels += direct[i].Label + " / ";
        }

        Assert.Contains("时间最短", allLabels);
        Assert.Contains("换乘最少", allLabels);
        Assert.Contains("站数最少", allLabels);
        Assert.Equal("时间最短", direct[0].Label.Split(" / ")[0]);

        // 每个方案都互不相同。
        List<PlanOption> options = _service.PlanAll(Id("南邮仙林校区"), Id("南京南站"));
        Assert.NotEmpty(options);
        for (int i = 0; i < options.Count; i++)
        {
            for (int j = i + 1; j < options.Count; j++)
            {
                Assert.False(TransitService.IsSamePlan(options[i].Itinerary, options[j].Itinerary));
            }
        }
    }

    [Fact]
    public void PlanOptionRemembersFirstStrategyAndTraceReachesDestination()
    {
        // 标签里第一个策略就是方案记下的策略；按它回放搜索，最后搜到的站是终点。
        string[] names = { "时间最短", "换乘最少", "站数最少" };
        Strategy[] strategies = { Strategy.ShortestTime, Strategy.FewestTransfers, Strategy.FewestStops };
        int from = Id("南邮仙林校区");
        int to = Id("南京南站");
        foreach (PlanOption option in _service.PlanAll(from, to))
        {
            Assert.Equal(strategies[Array.IndexOf(names, option.Label.Split(" / ")[0])], option.Strategy);

            List<SettledStop> order = _service.TraceSearch(Endpoint.AtStop(from), Endpoint.AtStop(to), new RouteOptions(option.Strategy));
            Assert.Equal(from, order[0].StopId);
            Assert.Equal(to, order[^1].StopId);
        }
    }

    [Fact]
    public void PlanAllReturnsEmptyWhenUnreachable()
    {
        int island = _db.AddStop("孤岛站", 0, 0);
        _service.Reload();
        Assert.Empty(_service.PlanAll(Id("南邮仙林校区"), island));
    }
}