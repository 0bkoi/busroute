using BusRoute.Core.Model;

namespace BusRoute.Core.Routing;

/// <summary>
/// 公交网络的图。节点是“某条线路上的第几站”，而不是站点本身，
/// 这样算法走到一个站时能分清自己在哪条线路上，才能统计换乘次数和等车时间。
/// </summary>
public class TransitGraph
{
    /// <summary>所有线路。节点里记录的“线路下标”就是这个数组的下标。</summary>
    private readonly Line[] _lines;

    /// <summary>每条线路第一个节点的编号。线路 l 的第 p 站对应节点 _lineFirstNode[l] + p。</summary>
    private readonly int[] _lineFirstNode;

    /// <summary>每个节点属于哪条线路（线路下标）。</summary>
    private readonly int[] _nodeLine;

    /// <summary>每个节点是所在线路的第几站（从 0 开始）。</summary>
    private readonly int[] _nodePosition;

    /// <summary>邻接表：_edges[n] 是从节点 n 出发的所有边。</summary>
    private readonly List<Edge>[] _edges;

    /// <summary>站点编号到节点列表的映射：经过这个站的每条线路各有一个节点。</summary>
    private readonly Dictionary<int, List<int>> _nodesAtStop;

    /// <summary>
    /// 根据线路建图。
    /// </summary>
    /// <param name="lines">所有线路。</param>
    /// <param name="timeSource">时间来源，乘车边和换乘边的分钟数都向它询问。</param>
    public TransitGraph(Line[] lines, ITravelTimeSource timeSource)
    {
        _lines = lines;

        // 第一步：给节点编号。把所有线路的站点依次排开，
        // 线路 0 占 0..n0-1，线路 1 紧接着往后排，以此类推。
        _lineFirstNode = new int[lines.Length];
        int nodeCount = 0;
        for (int l = 0; l < lines.Length; l++)
        {
            _lineFirstNode[l] = nodeCount;
            nodeCount += lines[l].StopIds.Length;
        }

        _nodeLine = new int[nodeCount];
        _nodePosition = new int[nodeCount];
        _edges = new List<Edge>[nodeCount];
        _nodesAtStop = new Dictionary<int, List<int>>();

        // 第二步：填写每个节点的信息，并登记“这个站上有哪些节点”。
        for (int l = 0; l < lines.Length; l++)
        {
            for (int p = 0; p < lines[l].StopIds.Length; p++)
            {
                int node = _lineFirstNode[l] + p;
                _nodeLine[node] = l;
                _nodePosition[node] = p;
                _edges[node] = new List<Edge>();

                int stopId = lines[l].StopIds[p];
                if (!_nodesAtStop.ContainsKey(stopId))
                {
                    _nodesAtStop[stopId] = new List<int>();
                }

                _nodesAtStop[stopId].Add(node);
            }
        }

        // 第三步：加乘车边。线路是单方向的，所以只从第 p 站连到第 p+1 站。
        for (int l = 0; l < lines.Length; l++)
        {
            for (int p = 0; p < lines[l].MinutesToNext.Length; p++)
            {
                int from = _lineFirstNode[l] + p;
                int ride = timeSource.GetRideMinutes(lines[l], p);
                _edges[from].Add(new Edge(from + 1, ride, false));
            }
        }

        // 第四步：加换乘边。同一个站上，不同线路的节点两两相连。
        foreach (KeyValuePair<int, List<int>> pair in _nodesAtStop)
        {
            int stopId = pair.Key;
            List<int> nodes = pair.Value;
            for (int i = 0; i < nodes.Count; i++)
            {
                for (int j = 0; j < nodes.Count; j++)
                {
                    int from = nodes[i];
                    int to = nodes[j];

                    // 同一条线路不算换乘（环线会两次经过同一个站）。
                    if (_nodeLine[from] == _nodeLine[to])
                    {
                        continue;
                    }

                    int wait = timeSource.GetWaitMinutes(stopId, lines[_nodeLine[to]]);
                    _edges[from].Add(new Edge(to, wait, true));
                }
            }
        }
    }

    /// <summary>节点总数，等于所有线路的站点数之和。</summary>
    public int NodeCount
    {
        get { return _edges.Length; }
    }

    /// <summary>
    /// 取从某个节点出发的所有边。
    /// </summary>
    /// <param name="node">节点编号。</param>
    /// <returns>这个节点的出边列表。</returns>
    public List<Edge> GetEdges(int node)
    {
        return _edges[node];
    }

    /// <summary>
    /// 取某个站上的所有节点（经过这个站的每条线路各一个）。
    /// </summary>
    /// <param name="stopId">站点编号。</param>
    /// <returns>节点编号列表；没有线路经过这个站时返回空列表。</returns>
    public List<int> GetNodesAtStop(int stopId)
    {
        if (_nodesAtStop.TryGetValue(stopId, out List<int>? nodes))
        {
            return nodes;
        }

        return new List<int>();
    }

    /// <summary>
    /// 取节点所在的线路。
    /// </summary>
    /// <param name="node">节点编号。</param>
    /// <returns>线路对象。</returns>
    public Line GetLine(int node)
    {
        return _lines[_nodeLine[node]];
    }

    /// <summary>
    /// 取节点对应的站点编号。
    /// </summary>
    /// <param name="node">节点编号。</param>
    /// <returns>站点编号。</returns>
    public int GetStopId(int node)
    {
        return _lines[_nodeLine[node]].StopIds[_nodePosition[node]];
    }
}