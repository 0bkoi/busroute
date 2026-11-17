using BusRoute.Core.Data;
using BusRoute.Core.Model;
using BusRoute.Core.Routing;

namespace BusRoute.Core;

/// <summary>
/// 界面层使用的统一入口：把数据库里的数据读进内存、建好图，并提供查询功能。
/// 命令行界面和图形界面都只和这个类打交道，不需要知道图和节点的存在。
/// </summary>
public class TransitService
{
    /// <summary>数据库，数据的唯一来源。</summary>
    private readonly TransitDatabase _database;

    /// <summary>时间来源：乘车、等车、步行的时间都从它取。可以换（见 <see cref="ChangeTimeSource"/>）。</summary>
    private ITravelTimeSource _timeSource;

    /// <summary>内存中的所有站点。</summary>
    private Stop[] _stops = new Stop[0];

    /// <summary>内存中的所有线路。</summary>
    private Line[] _lines = new Line[0];

    /// <summary>地铁站：有地铁线路经过的站点编号。</summary>
    private HashSet<int> _metroStations = new HashSet<int>();

    /// <summary>站点编号到站点对象的映射，用来由编号查站名。</summary>
    private Dictionary<int, Stop> _stopById = new Dictionary<int, Stop>();

    /// <summary>根据当前线路建好的图。</summary>
    private TransitGraph _graph;

    /// <summary>
    /// 创建服务并从数据库读入数据。
    /// </summary>
    /// <param name="database">已打开的数据库。</param>
    /// <param name="timeSource">时间来源。</param>
    public TransitService(TransitDatabase database, ITravelTimeSource timeSource)
    {
        _database = database;
        _timeSource = timeSource;
        _graph = new TransitGraph(_lines, _timeSource);
        Reload();
    }

    /// <summary>数据库。管理员的增删改操作直接调用它，做完后要调用 <see cref="Reload"/>。</summary>
    public TransitDatabase Database
    {
        get { return _database; }
    }

    /// <summary>所有站点。</summary>
    public Stop[] Stops
    {
        get { return _stops; }
    }

    /// <summary>所有线路。</summary>
    public Line[] Lines
    {
        get { return _lines; }
    }

    /// <summary>
    /// 重新从数据库读入站点和线路，并重新建图。数据被修改后必须调用。
    /// </summary>
    public void Reload()
    {
        _stops = _database.GetStops().ToArray();
        _lines = _database.GetLines().ToArray();

        _stopById = new Dictionary<int, Stop>();
        for (int i = 0; i < _stops.Length; i++)
        {
            _stopById[_stops[i].Id] = _stops[i];
        }

        _metroStations = new HashSet<int>();
        for (int i = 0; i < _lines.Length; i++)
        {
            if (_lines[i].Mode == TransitMode.Metro)
            {
                _metroStations.UnionWith(_lines[i].StopIds);
            }
        }

        _graph = new TransitGraph(_lines, _timeSource, _stops);
    }

    /// <summary>
    /// 判断一个站是不是地铁站（有地铁线路经过）。
    /// </summary>
    /// <param name="stopId">站点编号。</param>
    /// <returns>是地铁站返回 true。</returns>
    public bool IsMetroStation(int stopId)
    {
        return _metroStations.Contains(stopId);
    }

    /// <summary>
    /// 换一个时间来源（比如用户在设置里改了车速、步行速度），并重新建图。数据不用重新读。
    /// </summary>
    /// <param name="timeSource">新的时间来源。</param>
    public void ChangeTimeSource(ITravelTimeSource timeSource)
    {
        _timeSource = timeSource;
        _graph = new TransitGraph(_lines, _timeSource, _stops);
    }

    /// <summary>
    /// 由站点编号查站名。
    /// </summary>
    /// <param name="stopId">站点编号。</param>
    /// <returns>站名；编号不存在时返回带编号的占位文字。</returns>
    public string GetStopName(int stopId)
    {
        if (_stopById.TryGetValue(stopId, out Stop? stop))
        {
            return stop.Name;
        }

        return "未知站点#" + stopId;
    }

    /// <summary>
    /// 按关键字模糊查找站点，匹配得越好排得越靠前。匹配和排序的规则见 <see cref="NameSearch"/>；
    /// 排好以后再把地铁站挪到最前面（地铁站之间、公交站之间的先后不变），
    /// 否则搜“新街口”时，地铁站会排在“新街口东”“新街口北”这些名字更短的公交站后面。
    /// </summary>
    /// <param name="keyword">关键字，例如“南邮”。</param>
    /// <returns>匹配的站点列表，按匹配程度从好到差排列。</returns>
    public List<Stop> FindStops(string keyword)
    {
        // 把站名单独取出来交给 NameSearch，它返回匹配的下标，再按下标取回站点。
        string[] names = new string[_stops.Length];
        for (int i = 0; i < _stops.Length; i++)
        {
            names[i] = _stops[i].Name;
        }

        int[] found = NameSearch.Search(keyword, names);
        List<Stop> result = new List<Stop>();
        for (int i = 0; i < found.Length; i++)
        {
            result.Add(_stops[found[i]]);
        }

        // OrderBy 是稳定排序：只按“是不是地铁站”分前后，同一类里保持原来的顺序。
        return result.OrderBy(stop => IsMetroStation(stop.Id) ? 0 : 1).ToList();
    }

    /// <summary>
    /// 按关键字模糊查找线路，规则和查找站点完全相同。车次查询用它。
    /// </summary>
    /// <param name="keyword">关键字，例如“D1”；为空时返回全部线路。</param>
    /// <returns>匹配的线路列表，按匹配程度从好到差排列。</returns>
    public List<Line> FindLines(string keyword)
    {
        string[] names = new string[_lines.Length];
        for (int i = 0; i < _lines.Length; i++)
        {
            names[i] = _lines[i].Name;
        }

        int[] found = NameSearch.Search(keyword, names);
        List<Line> result = new List<Line>();
        for (int i = 0; i < found.Length; i++)
        {
            result.Add(_lines[found[i]]);
        }

        return result;
    }

    /// <summary>
    /// 规划乘车方案（站到站，步行上限用默认值）。
    /// </summary>
    /// <param name="fromStopId">起点站编号。</param>
    /// <param name="toStopId">终点站编号。</param>
    /// <param name="strategy">选路策略。</param>
    /// <returns>乘车方案；到不了时返回 null。</returns>
    public Itinerary? Plan(int fromStopId, int toStopId, Strategy strategy)
    {
        return RoutePlanner.Plan(_graph, fromStopId, toStopId, new RouteOptions(strategy));
    }

    /// <summary>
    /// 规划出行方案。起点和终点可以是站点，也可以是任意位置。
    /// </summary>
    /// <param name="from">起点。</param>
    /// <param name="to">终点。</param>
    /// <param name="options">查询条件。步行上限不超过 <see cref="TransitGraph.MaxWalkEdgeMeters"/>（图里只建了这么远的步行边）。</param>
    /// <returns>出行方案；到不了时返回 null。</returns>
    public Itinerary? Plan(Endpoint from, Endpoint to, RouteOptions options)
    {
        return RoutePlanner.Plan(_graph, from, to, options);
    }

    /// <summary>
    /// 按某种策略重新搜索一次，返回搜索过程：各个站按被搜到的先后排好。用来在地图上回放搜索过程。
    /// 和 <see cref="Plan(Endpoint, Endpoint, RouteOptions)"/> 用的是同一个算法、同样的条件，只是多了记录。
    /// </summary>
    /// <param name="from">起点。</param>
    /// <param name="to">终点。</param>
    /// <param name="options">查询条件。</param>
    /// <returns>按被搜到的先后顺序排好的站。</returns>
    public List<SettledStop> TraceSearch(Endpoint from, Endpoint to, RouteOptions options)
    {
        SearchTrace trace = new SearchTrace();
        List<WalkLink> starts = _graph.StartLinks(from, options.MaxWalkMeters);
        List<WalkLink> ends = _graph.EndLinks(to, options.MaxWalkMeters);
        PathFinder.FindPath(_graph, starts, ends, options, trace);
        return trace.ToStops(_graph);
    }

    /// <summary>
    /// 三种策略各算一个方案，供用户比较和挑选（站到站，步行上限用默认值）。
    /// </summary>
    /// <param name="fromStopId">起点站编号。</param>
    /// <param name="toStopId">终点站编号。</param>
    /// <returns>互不相同的方案，按“时间最短、换乘最少、站数最少”的顺序；到不了时返回空列表。</returns>
    public List<PlanOption> PlanAll(int fromStopId, int toStopId)
    {
        return PlanAll(Endpoint.AtStop(fromStopId), Endpoint.AtStop(toStopId), new RouteOptions());
    }

    /// <summary>
    /// 三种策略各算一个方案，供用户比较和挑选。不同策略可能算出同一个方案，
    /// 相同的合并成一个，标签写在一起。命令行界面和图形界面的路线查询都用它。
    /// </summary>
    /// <param name="from">起点。</param>
    /// <param name="to">终点。</param>
    /// <param name="options">查询条件。其中的策略不用管，三种策略都会算一遍。</param>
    /// <returns>互不相同的方案，按“时间最短、换乘最少、站数最少”的顺序；到不了时返回空列表。</returns>
    public List<PlanOption> PlanAll(Endpoint from, Endpoint to, RouteOptions options)
    {
        Strategy[] strategies = { Strategy.ShortestTime, Strategy.FewestTransfers, Strategy.FewestStops };
        string[] names = { "时间最短", "换乘最少", "站数最少" };

        List<PlanOption> result = new List<PlanOption>();
        for (int i = 0; i < strategies.Length; i++)
        {
            // 其他条件不变，只换策略。
            Itinerary? plan = Plan(from, to, options with { Strategy = strategies[i] });
            if (plan == null)
            {
                // 一种策略到不了，其他策略也到不了。
                return result;
            }

            // 和前面已有的方案比较，相同就只把标签并过去。
            bool merged = false;
            for (int k = 0; k < result.Count; k++)
            {
                if (IsSamePlan(result[k].Itinerary, plan))
                {
                    result[k] = new PlanOption(result[k].Label + " / " + names[i], result[k].Itinerary, result[k].Strategy);
                    merged = true;
                    break;
                }
            }

            if (!merged)
            {
                result.Add(new PlanOption(names[i], plan, strategies[i]));
            }
        }

        return result;
    }

    /// <summary>
    /// 判断两个方案是不是同一个：段数相同，每段的线路和上下车站都相同（都只走路时也算相同）。
    /// </summary>
    /// <param name="a">第一个方案。</param>
    /// <param name="b">第二个方案。</param>
    /// <returns>相同返回 true。</returns>
    public static bool IsSamePlan(Itinerary a, Itinerary b)
    {
        if (a.Segments.Count != b.Segments.Count)
        {
            return false;
        }

        for (int i = 0; i < a.Segments.Count; i++)
        {
            RideSegment x = a.Segments[i];
            RideSegment y = b.Segments[i];
            if (x.Line.Id != y.Line.Id
                || x.StopIds[0] != y.StopIds[0]
                || x.StopIds[x.StopIds.Count - 1] != y.StopIds[y.StopIds.Count - 1])
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// 找出所有能直达的线路。
    /// </summary>
    /// <param name="fromStopId">起点站编号。</param>
    /// <param name="toStopId">终点站编号。</param>
    /// <returns>直达线路列表。</returns>
    public List<Line> FindDirectLines(int fromStopId, int toStopId)
    {
        return RoutePlanner.FindDirectLines(_lines, fromStopId, toStopId);
    }
}