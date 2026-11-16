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

    /// <summary>时间来源：乘车时间和换乘等车时间都从它取。</summary>
    private readonly ITravelTimeSource _timeSource;

    /// <summary>内存中的所有站点。</summary>
    private Stop[] _stops = new Stop[0];

    /// <summary>内存中的所有线路。</summary>
    private Line[] _lines = new Line[0];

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

        _graph = new TransitGraph(_lines, _timeSource);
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
    /// 按关键字模糊查找站点。匹配得越好排得越靠前，分四档：
    /// 站名和关键字完全相同；站名以关键字开头；站名里连续包含关键字；
    /// 关键字的每个字都按顺序出现在站名里（中间可以隔着别的字，例如“南邮”匹配“南京邮电大学”）。
    /// </summary>
    /// <param name="keyword">关键字。</param>
    /// <returns>匹配的站点列表，按匹配程度从好到差排列。</returns>
    public List<Stop> FindStops(string keyword)
    {
        // 四档各用一个列表，最后按顺序接起来。
        List<Stop> exact = new List<Stop>();
        List<Stop> prefix = new List<Stop>();
        List<Stop> contains = new List<Stop>();
        List<Stop> scattered = new List<Stop>();

        for (int i = 0; i < _stops.Length; i++)
        {
            string name = _stops[i].Name;
            if (name.Equals(keyword, StringComparison.OrdinalIgnoreCase))
            {
                exact.Add(_stops[i]);
            }
            else if (name.StartsWith(keyword, StringComparison.OrdinalIgnoreCase))
            {
                prefix.Add(_stops[i]);
            }
            else if (name.Contains(keyword, StringComparison.OrdinalIgnoreCase))
            {
                contains.Add(_stops[i]);
            }
            else if (IsSubsequence(keyword, name))
            {
                scattered.Add(_stops[i]);
            }
        }

        List<Stop> result = new List<Stop>();
        result.AddRange(exact);
        result.AddRange(prefix);
        result.AddRange(contains);
        result.AddRange(scattered);
        return result;
    }

    /// <summary>
    /// 判断关键字的每个字符是否都按顺序出现在文字里（不要求相邻）。
    /// </summary>
    /// <param name="keyword">关键字。</param>
    /// <param name="text">被查找的文字。</param>
    /// <returns>是则返回 true；关键字为空时返回 false。</returns>
    public static bool IsSubsequence(string keyword, string text)
    {
        if (keyword.Length == 0)
        {
            return false;
        }

        // matched 是关键字里已经对上的字符数。从左到右扫一遍文字，对上一个就前进一个。
        int matched = 0;
        for (int i = 0; i < text.Length && matched < keyword.Length; i++)
        {
            if (char.ToUpperInvariant(text[i]) == char.ToUpperInvariant(keyword[matched]))
            {
                matched++;
            }
        }

        return matched == keyword.Length;
    }

    /// <summary>
    /// 按关键字查找线路：线路名里包含关键字的都算，以关键字开头的排在前面。车次查询用它。
    /// </summary>
    /// <param name="keyword">关键字，例如“D1”。</param>
    /// <returns>匹配的线路列表。</returns>
    public List<Line> FindLines(string keyword)
    {
        List<Line> prefix = new List<Line>();
        List<Line> contains = new List<Line>();
        for (int i = 0; i < _lines.Length; i++)
        {
            if (_lines[i].Name.StartsWith(keyword, StringComparison.OrdinalIgnoreCase))
            {
                prefix.Add(_lines[i]);
            }
            else if (_lines[i].Name.Contains(keyword, StringComparison.OrdinalIgnoreCase))
            {
                contains.Add(_lines[i]);
            }
        }

        prefix.AddRange(contains);
        return prefix;
    }

    /// <summary>
    /// 规划乘车方案。
    /// </summary>
    /// <param name="fromStopId">起点站编号。</param>
    /// <param name="toStopId">终点站编号。</param>
    /// <param name="strategy">选路策略。</param>
    /// <returns>乘车方案；到不了时返回 null。</returns>
    public Itinerary? Plan(int fromStopId, int toStopId, Strategy strategy)
    {
        return RoutePlanner.Plan(_graph, fromStopId, toStopId, strategy);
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