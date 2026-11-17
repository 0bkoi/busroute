using BusRoute.Core.Model;

namespace BusRoute.Core.Routing;

/// <summary>
/// 公交网络的图。有两类节点：
/// <list type="bullet">
/// <item>线路节点：“某条线路上的第几站”。算法走到一个线路节点时知道自己在哪条线路上，才能统计换乘和等车。</item>
/// <item>站点节点：每个站两个，“到站”和“出发”。上下车、换乘、步行都经过它们。</item>
/// </list>
/// 边有五种（见 <see cref="EdgeKind"/>）：乘车、下车、原地不走、步行、上车。
/// 例如在 B 站下车、走到附近的 C 站换乘 2 路，2 路 C 的下一站是 D：…… → 1 路 B → B 到站 → C 出发 → 2 路 D → ……
/// 上车边直接连到下一站，上车就至少坐一站。
/// <para>
/// 步行边只从“到站”连到“出发”，所以每走一段路之后必须上车，不会出现连着走好几段的情况。
/// 步行边按最远 <see cref="MaxWalkEdgeMeters"/> 米建好；查询时再按用户设定的上限跳过走得太远的边，
/// 所以改步行上限不用重新建图。
/// </para>
/// </summary>
public class TransitGraph
{
    /// <summary>建图时，相距多少米以内（按步行距离算）的两个站之间建步行边。查询时的步行上限不能超过它。</summary>
    public const int MaxWalkEdgeMeters = 1000;

    /// <summary>步行速度：每分钟走多少米（约每小时 4.8 公里）。</summary>
    public const int WalkMetersPerMinute = 80;

    /// <summary>
    /// 把站点按位置分进网格时，每个格子的边长（度）。0.01 度约 1 公里，比最远的步行直线距离（约 770 米）大，
    /// 所以找附近的站只要看自己的格子和周围 8 个格子。
    /// </summary>
    private const double GridSize = 0.01;

    /// <summary>所有线路。线路节点里记录的“线路下标”就是这个数组的下标。</summary>
    private readonly Line[] _lines;

    /// <summary>每条线路第一个节点的编号。线路 l 的第 p 站对应节点 _lineFirstNode[l] + p。</summary>
    private readonly int[] _lineFirstNode;

    /// <summary>线路节点一共有多少个。编号比它小的是线路节点，大于等于它的是站点节点。</summary>
    private readonly int _lineNodeCount;

    /// <summary>每个线路节点属于哪条线路（线路下标）。</summary>
    private readonly int[] _nodeLine;

    /// <summary>每个线路节点是所在线路的第几站（从 0 开始）。</summary>
    private readonly int[] _nodePosition;

    /// <summary>每个节点（两类都有）在哪个站：站点编号。</summary>
    private readonly int[] _nodeStop;

    /// <summary>邻接表：_edges[n] 是从节点 n 出发的所有边。</summary>
    private readonly List<Edge>[] _edges;

    /// <summary>
    /// 站点编号 → 站点序号 s。第 s 个站的“到站”节点是 _lineNodeCount + 2s，“出发”节点是 _lineNodeCount + 2s + 1。
    /// </summary>
    private readonly Dictionary<int, int> _stationOfStop;

    /// <summary>每个站的位置（站点序号做下标）；经纬度都是 0 表示没有位置，这样的站不参与步行。</summary>
    private readonly GeoPoint[] _stationPosition;

    /// <summary>每个站的站点编号（站点序号做下标）。</summary>
    private readonly int[] _stationStopId;

    /// <summary>网格：格子坐标 → 落在这个格子里的站点序号。用来快速找附近的站。</summary>
    private readonly Dictionary<(int Row, int Column), List<int>> _grid;

    /// <summary>站点编号 → 这个站上的线路节点：经过这个站的每条线路各有一个。</summary>
    private readonly Dictionary<int, List<int>> _nodesAtStop;

    /// <summary>
    /// 根据线路建图。
    /// </summary>
    /// <param name="lines">所有线路。</param>
    /// <param name="timeSource">时间来源，乘车边和上车边的分钟数都向它询问。</param>
    /// <param name="stops">所有站点（带位置），用来建步行边；不给时不建步行边，只能在同一个站换乘。</param>
    public TransitGraph(Line[] lines, ITravelTimeSource timeSource, Stop[]? stops = null)
    {
        _lines = lines;

        // 第一步：给线路节点编号。把所有线路的站点依次排开，
        // 线路 0 占 0..n0-1，线路 1 紧接着往后排，以此类推。
        _lineFirstNode = new int[lines.Length];
        int lineNodeCount = 0;
        for (int l = 0; l < lines.Length; l++)
        {
            _lineFirstNode[l] = lineNodeCount;
            lineNodeCount += lines[l].StopIds.Length;
        }

        _lineNodeCount = lineNodeCount;

        // 第二步：给站点编序号。先放传进来的站点（有位置），再补上线路里出现、但不在站点列表里的站（没有位置）。
        _stationOfStop = new Dictionary<int, int>();
        List<int> stationStopIds = new List<int>();
        List<GeoPoint> stationPositions = new List<GeoPoint>();
        if (stops != null)
        {
            for (int i = 0; i < stops.Length; i++)
            {
                if (!_stationOfStop.ContainsKey(stops[i].Id))
                {
                    _stationOfStop[stops[i].Id] = stationStopIds.Count;
                    stationStopIds.Add(stops[i].Id);
                    stationPositions.Add(new GeoPoint(stops[i].Latitude, stops[i].Longitude));
                }
            }
        }

        for (int l = 0; l < lines.Length; l++)
        {
            for (int p = 0; p < lines[l].StopIds.Length; p++)
            {
                int stopId = lines[l].StopIds[p];
                if (!_stationOfStop.ContainsKey(stopId))
                {
                    _stationOfStop[stopId] = stationStopIds.Count;
                    stationStopIds.Add(stopId);
                    stationPositions.Add(new GeoPoint(0, 0));
                }
            }
        }

        _stationStopId = stationStopIds.ToArray();
        _stationPosition = stationPositions.ToArray();

        // 节点总数：线路节点，加上每个站两个站点节点。
        int nodeCount = lineNodeCount + 2 * _stationStopId.Length;
        _nodeLine = new int[lineNodeCount];
        _nodePosition = new int[lineNodeCount];
        _nodeStop = new int[nodeCount];
        _edges = new List<Edge>[nodeCount];
        _nodesAtStop = new Dictionary<int, List<int>>();
        for (int n = 0; n < nodeCount; n++)
        {
            _edges[n] = new List<Edge>();
        }

        // 第三步：填写每个节点的信息，并登记“这个站上有哪些线路节点”。
        for (int l = 0; l < lines.Length; l++)
        {
            for (int p = 0; p < lines[l].StopIds.Length; p++)
            {
                int node = _lineFirstNode[l] + p;
                int stopId = lines[l].StopIds[p];
                _nodeLine[node] = l;
                _nodePosition[node] = p;
                _nodeStop[node] = stopId;

                if (!_nodesAtStop.ContainsKey(stopId))
                {
                    _nodesAtStop[stopId] = new List<int>();
                }

                _nodesAtStop[stopId].Add(node);
            }
        }

        for (int s = 0; s < _stationStopId.Length; s++)
        {
            _nodeStop[ArriveNodeOf(s)] = _stationStopId[s];
            _nodeStop[DepartNodeOf(s)] = _stationStopId[s];
        }

        // 第四步：乘车边。线路是单方向的，所以只从第 p 站连到第 p+1 站。
        for (int l = 0; l < lines.Length; l++)
        {
            for (int p = 0; p < lines[l].MinutesToNext.Length; p++)
            {
                int from = _lineFirstNode[l] + p;
                int ride = timeSource.GetRideMinutes(lines[l], p);
                _edges[from].Add(new Edge(from + 1, ride, EdgeKind.Ride));
            }
        }

        // 第五步：上车边和下车边。起点站只能上车，终点站只能下车（在起点站下车、在终点站上车都没有意义）。
        // 上车边从这一站的“出发”节点直接连到这条线路下一站的节点，代价是等车时间加这一站的乘车时间。
        // 如果连到这一站自己的节点，就能“上车后马上下车”，等于在站与站之间连着走路，绕开了步行的规定。
        for (int l = 0; l < lines.Length; l++)
        {
            int last = lines[l].StopIds.Length - 1;
            for (int p = 0; p <= last; p++)
            {
                int node = _lineFirstNode[l] + p;
                int station = _stationOfStop[lines[l].StopIds[p]];

                if (p > 0)
                {
                    _edges[node].Add(new Edge(ArriveNodeOf(station), 0, EdgeKind.Alight));
                }

                if (p < last)
                {
                    int wait = timeSource.GetWaitMinutes(lines[l].StopIds[p], lines[l]);
                    int ride = timeSource.GetRideMinutes(lines[l], p);
                    _edges[DepartNodeOf(station)].Add(new Edge(node + 1, wait + ride, EdgeKind.Board));
                }
            }
        }

        // 第六步：原地不走的边，每个站一条：到站 → 出发。同一个站换乘就走它。
        for (int s = 0; s < _stationStopId.Length; s++)
        {
            _edges[ArriveNodeOf(s)].Add(new Edge(DepartNodeOf(s), 0, EdgeKind.Stay));
        }

        // 第七步：步行边。先把有位置的站分进网格，再给每个站找附近的站。
        _grid = new Dictionary<(int Row, int Column), List<int>>();
        for (int s = 0; s < _stationPosition.Length; s++)
        {
            if (HasPosition(s))
            {
                (int Row, int Column) cell = CellOf(_stationPosition[s]);
                if (!_grid.ContainsKey(cell))
                {
                    _grid[cell] = new List<int>();
                }

                _grid[cell].Add(s);
            }
        }

        for (int s = 0; s < _stationPosition.Length; s++)
        {
            if (!HasPosition(s))
            {
                continue;
            }

            List<(int Station, int Meters)> nearby = FindNearbyStations(_stationPosition[s], MaxWalkEdgeMeters);
            for (int i = 0; i < nearby.Count; i++)
            {
                int other = nearby[i].Station;
                if (other != s)
                {
                    int meters = nearby[i].Meters;
                    _edges[ArriveNodeOf(s)].Add(new Edge(DepartNodeOf(other), WalkMinutes(meters), EdgeKind.Walk, meters));
                }
            }
        }
    }

    /// <summary>节点总数。</summary>
    public int NodeCount
    {
        get { return _edges.Length; }
    }

    /// <summary>
    /// 取从某个节点出发的所有边。
    /// </summary>
    /// <param name="node">节点编号。</param>
    /// <returns>边列表。</returns>
    public List<Edge> GetEdges(int node)
    {
        return _edges[node];
    }

    /// <summary>
    /// 取某个站上的所有线路节点（经过这个站的每条线路各一个）。
    /// </summary>
    /// <param name="stopId">站点编号。</param>
    /// <returns>线路节点列表；没有线路经过时为空。</returns>
    public List<int> GetNodesAtStop(int stopId)
    {
        if (_nodesAtStop.TryGetValue(stopId, out List<int>? nodes))
        {
            return nodes;
        }

        return new List<int>();
    }

    /// <summary>
    /// 判断一个节点是不是线路节点。
    /// </summary>
    /// <param name="node">节点编号。</param>
    /// <returns>是线路节点返回 true，是站点节点（到站或出发）返回 false。</returns>
    public bool IsLineNode(int node)
    {
        return node < _lineNodeCount;
    }

    /// <summary>
    /// 取线路节点所在的线路。
    /// </summary>
    /// <param name="node">线路节点编号。</param>
    /// <returns>线路。</returns>
    /// <exception cref="ArgumentException">不是线路节点时抛出。</exception>
    public Line GetLine(int node)
    {
        if (!IsLineNode(node))
        {
            throw new ArgumentException("站点节点不属于任何线路。", nameof(node));
        }

        return _lines[_nodeLine[node]];
    }

    /// <summary>
    /// 取节点所在的站。
    /// </summary>
    /// <param name="node">节点编号（两类节点都可以）。</param>
    /// <returns>站点编号。</returns>
    public int GetStopId(int node)
    {
        return _nodeStop[node];
    }

    /// <summary>
    /// 取某个站的“到站”节点。
    /// </summary>
    /// <param name="stopId">站点编号。</param>
    /// <returns>节点编号；图里没有这个站时返回 -1。</returns>
    public int ArriveNode(int stopId)
    {
        return _stationOfStop.TryGetValue(stopId, out int station) ? ArriveNodeOf(station) : -1;
    }

    /// <summary>
    /// 取某个站的“出发”节点。
    /// </summary>
    /// <param name="stopId">站点编号。</param>
    /// <returns>节点编号；图里没有这个站时返回 -1。</returns>
    public int DepartNode(int stopId)
    {
        return _stationOfStop.TryGetValue(stopId, out int station) ? DepartNodeOf(station) : -1;
    }

    /// <summary>
    /// 起点在图里从哪些节点开始：是站点就从它的“到站”节点开始（之后可以原地上车，也可以走到附近的站）；
    /// 是位置就从附近每个站的“出发”节点开始，先走过去。
    /// </summary>
    /// <param name="from">起点。</param>
    /// <param name="maxWalkMeters">最多走多少米。</param>
    /// <returns>开始的节点，以及走到那里要多少米、多少分钟。</returns>
    public List<WalkLink> StartLinks(Endpoint from, int maxWalkMeters)
    {
        List<WalkLink> links = new List<WalkLink>();
        if (from.Location is GeoPoint location)
        {
            List<(int Station, int Meters)> nearby = FindNearbyStations(location, maxWalkMeters);
            for (int i = 0; i < nearby.Count; i++)
            {
                links.Add(new WalkLink(DepartNodeOf(nearby[i].Station), nearby[i].Meters, WalkMinutes(nearby[i].Meters)));
            }
        }
        else if (ArriveNode(from.StopId) >= 0)
        {
            links.Add(new WalkLink(ArriveNode(from.StopId), 0, 0));
        }

        return links;
    }

    /// <summary>
    /// 终点在图里由哪些节点到达：是站点就是它的“出发”节点（坐车到这个站、或者走到这个站都会经过它）；
    /// 是位置就是附近每个站的“到站”节点，下车后再走过去。
    /// </summary>
    /// <param name="to">终点。</param>
    /// <param name="maxWalkMeters">最多走多少米。</param>
    /// <returns>到达的节点，以及从那里走到终点要多少米、多少分钟。</returns>
    public List<WalkLink> EndLinks(Endpoint to, int maxWalkMeters)
    {
        List<WalkLink> links = new List<WalkLink>();
        if (to.Location is GeoPoint location)
        {
            List<(int Station, int Meters)> nearby = FindNearbyStations(location, maxWalkMeters);
            for (int i = 0; i < nearby.Count; i++)
            {
                links.Add(new WalkLink(ArriveNodeOf(nearby[i].Station), nearby[i].Meters, WalkMinutes(nearby[i].Meters)));
            }
        }
        else if (DepartNode(to.StopId) >= 0)
        {
            links.Add(new WalkLink(DepartNode(to.StopId), 0, 0));
        }

        return links;
    }

    /// <summary>
    /// 步行的米数换算成分钟数：按每分钟 <see cref="WalkMetersPerMinute"/> 米，不足一分钟按一分钟算。
    /// </summary>
    /// <param name="meters">米数。</param>
    /// <returns>分钟数，至少为 1。</returns>
    public static int WalkMinutes(int meters)
    {
        return Math.Max(1, (meters + WalkMetersPerMinute - 1) / WalkMetersPerMinute);
    }

    /// <summary>
    /// 找某个位置附近、步行距离在 maxMeters 以内的站。只看位置所在的格子和周围 8 个格子。
    /// 步行距离按直线距离乘绕路系数（<see cref="Geo.DetourFactor"/>）估算，因为路不是直的。
    /// </summary>
    /// <param name="position">位置。</param>
    /// <param name="maxMeters">最远多少米。</param>
    /// <returns>站点序号和步行米数。</returns>
    private List<(int Station, int Meters)> FindNearbyStations(GeoPoint position, int maxMeters)
    {
        List<(int Station, int Meters)> result = new List<(int Station, int Meters)>();
        (int row, int column) = CellOf(position);
        for (int dr = -1; dr <= 1; dr++)
        {
            for (int dc = -1; dc <= 1; dc++)
            {
                if (!_grid.TryGetValue((row + dr, column + dc), out List<int>? cell))
                {
                    continue;
                }

                for (int i = 0; i < cell.Count; i++)
                {
                    GeoPoint other = _stationPosition[cell[i]];
                    double km = Geo.DistanceKm(position.Latitude, position.Longitude, other.Latitude, other.Longitude);
                    int meters = (int)Math.Round(km * 1000 * Geo.DetourFactor);
                    if (meters <= maxMeters)
                    {
                        result.Add((cell[i], meters));
                    }
                }
            }
        }

        return result;
    }

    /// <summary>
    /// 一个位置落在网格的哪个格子里。
    /// </summary>
    /// <param name="position">位置。</param>
    /// <returns>格子的行和列。</returns>
    private static (int Row, int Column) CellOf(GeoPoint position)
    {
        return ((int)Math.Floor(position.Latitude / GridSize), (int)Math.Floor(position.Longitude / GridSize));
    }

    /// <summary>
    /// 第 s 个站有没有位置。
    /// </summary>
    /// <param name="station">站点序号。</param>
    /// <returns>有位置返回 true。</returns>
    private bool HasPosition(int station)
    {
        return _stationPosition[station].Latitude != 0 || _stationPosition[station].Longitude != 0;
    }

    /// <summary>
    /// 第 s 个站的“到站”节点编号。
    /// </summary>
    /// <param name="station">站点序号。</param>
    /// <returns>节点编号。</returns>
    private int ArriveNodeOf(int station)
    {
        return _lineNodeCount + 2 * station;
    }

    /// <summary>
    /// 第 s 个站的“出发”节点编号。
    /// </summary>
    /// <param name="station">站点序号。</param>
    /// <returns>节点编号。</returns>
    private int DepartNodeOf(int station)
    {
        return _lineNodeCount + 2 * station + 1;
    }
}