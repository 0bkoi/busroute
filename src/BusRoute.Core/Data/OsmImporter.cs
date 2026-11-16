using System.Text.Json;

using BusRoute.Core.Model;

namespace BusRoute.Core.Data;

/// <summary>
/// 从 OpenStreetMap 批量导入公交线路。输入是 Overpass API 导出的 JSON 文件，
/// 里面有两类元素：node（节点，这里是站点，带经纬度和名字）
/// 和 relation（关系，这里是公交线路，按顺序列出它的成员节点）。
/// </summary>
public static class OsmImporter
{
    /// <summary>没有标注首班时间的线路使用的默认值。</summary>
    public const string DefaultFirstBus = "06:00";

    /// <summary>没有标注末班时间的线路使用的默认值。</summary>
    public const string DefaultLastBus = "22:00";

    /// <summary>
    /// 文件里的一个有名字的站点节点。
    /// </summary>
    private sealed class OsmStop
    {
        /// <summary>站名。</summary>
        public string Name = "";

        /// <summary>纬度。</summary>
        public double Latitude;

        /// <summary>经度。</summary>
        public double Longitude;
    }

    /// <summary>
    /// 读取 Overpass 导出的 JSON 文件，把其中的公交线路和站点写入数据库。
    /// 数据库里已有的同名站点会被复用，已有的同名线路会被跳过。
    /// </summary>
    /// <param name="database">已打开的数据库。</param>
    /// <param name="jsonPath">JSON 文件的路径。</param>
    /// <returns>导入统计。</returns>
    /// <exception cref="FileNotFoundException">文件不存在时抛出。</exception>
    /// <exception cref="JsonException">文件不是合法的 JSON 时抛出。</exception>
    /// <exception cref="InvalidDataException">文件是 JSON 但不是 Overpass 导出的格式时抛出。</exception>
    public static ImportResult Import(TransitDatabase database, string jsonPath)
    {
        // 文件操作：把整个文件读成字节，再解析成 JSON 文档。
        byte[] bytes = File.ReadAllBytes(jsonPath);
        using JsonDocument document = JsonDocument.Parse(bytes);
        return ImportDocument(database, document.RootElement);
    }

    /// <summary>
    /// 把已经解析好的 Overpass JSON 文档写入数据库。
    /// </summary>
    /// <param name="database">已打开的数据库。</param>
    /// <param name="root">JSON 文档的根元素。</param>
    /// <returns>导入统计。</returns>
    /// <exception cref="InvalidDataException">文档不是 Overpass 导出的格式时抛出。</exception>
    public static ImportResult ImportDocument(TransitDatabase database, JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object
            || !root.TryGetProperty("elements", out JsonElement elements)
            || elements.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidDataException("文件不是 Overpass 导出的格式：找不到 elements 数组。");
        }

        // 第一遍：收集所有有名字的节点，按节点编号存起来。
        Dictionary<long, OsmStop> nodes = new Dictionary<long, OsmStop>();
        foreach (JsonElement element in elements.EnumerateArray())
        {
            if (GetString(element, "type") != "node")
            {
                continue;
            }

            string? name = GetTag(element, "name");
            if (name == null)
            {
                continue;
            }

            OsmStop stop = new OsmStop();
            stop.Name = name.Trim();
            stop.Latitude = element.GetProperty("lat").GetDouble();
            stop.Longitude = element.GetProperty("lon").GetDouble();
            nodes[element.GetProperty("id").GetInt64()] = stop;
        }

        ImportResult result = new ImportResult();

        // 站名到站点编号的缓存，避免每次都查数据库。
        Dictionary<string, int> stopIdByName = new Dictionary<string, int>();

        // 本次导入已经用过的线路名，用来保证名字不重复。
        HashSet<string> usedNames = new HashSet<string>();

        // 几百条线路放在一个批量操作里写入。
        database.BeginBatch();

        // 第二遍：逐条处理线路。
        foreach (JsonElement element in elements.EnumerateArray())
        {
            if (GetString(element, "type") != "relation")
            {
                continue;
            }

            // 一个关系里的站点按角色分成三组：
            // 只属于去程的（forward）、只属于回程的（backward）、两个方向共用的（其余）。
            // 新格式的数据一个关系只有一个方向，全部落在“共用”组里。
            List<OsmStop> forwardStops = new List<OsmStop>();
            List<OsmStop> backwardStops = new List<OsmStop>();
            bool hasDirectionRoles = false;

            foreach (JsonElement member in element.GetProperty("members").EnumerateArray())
            {
                if (GetString(member, "type") != "node")
                {
                    continue;
                }

                // 没有名字的节点不在 nodes 里，直接跳过。
                if (!nodes.TryGetValue(member.GetProperty("ref").GetInt64(), out OsmStop? stop))
                {
                    continue;
                }

                string role = GetString(member, "role") ?? "";
                if (role.StartsWith("forward", StringComparison.Ordinal))
                {
                    hasDirectionRoles = true;
                    forwardStops.Add(stop);
                }
                else if (role.StartsWith("backward", StringComparison.Ordinal))
                {
                    hasDirectionRoles = true;
                    backwardStops.Add(stop);
                }
                else
                {
                    // 共用的站点两个方向都经过。
                    forwardStops.Add(stop);
                    backwardStops.Add(stop);
                }
            }

            string baseName = GetBaseName(element);
            string firstBus = DefaultFirstBus;
            string lastBus = DefaultLastBus;
            ReadServiceHours(element, ref firstBus, ref lastBus);

            AddLine(database, result, stopIdByName, usedNames, baseName, firstBus, lastBus, forwardStops);

            // 旧格式：同一个关系里还有回程，站点顺序倒过来就是回程线路。
            if (hasDirectionRoles)
            {
                backwardStops.Reverse();
                AddLine(database, result, stopIdByName, usedNames, baseName, firstBus, lastBus, backwardStops);
            }
        }

        database.CommitBatch();
        return result;
    }

    /// <summary>
    /// 给线路取一个简短的名字。优先用线路编号（ref 标签，如“5”变成“5路”），
    /// 因为 name 标签往往很长，还自带起终点；没有编号时才用 name。
    /// </summary>
    /// <param name="relation">线路关系。</param>
    /// <returns>线路的基本名字，不含方向。</returns>
    private static string GetBaseName(JsonElement relation)
    {
        string? reference = GetTag(relation, "ref");
        if (reference != null && reference.Trim().Length > 0)
        {
            reference = reference.Trim();

            // 编号本身已经带“路”或“线”的不再重复加。
            if (reference.EndsWith('路') || reference.EndsWith('线'))
            {
                return reference;
            }

            return reference + "路";
        }

        return GetTag(relation, "name") ?? "未命名线路";
    }

    /// <summary>
    /// 把一个方向的站点序列作为一条线路写入数据库。
    /// </summary>
    /// <param name="database">数据库。</param>
    /// <param name="result">导入统计，这里会更新其中的计数。</param>
    /// <param name="stopIdByName">站名到站点编号的缓存。</param>
    /// <param name="usedNames">本次导入已经用过的线路名。</param>
    /// <param name="baseName">线路的原名。</param>
    /// <param name="firstBus">首班车时间。</param>
    /// <param name="lastBus">末班车时间。</param>
    /// <param name="rawStops">这个方向依次经过的站点，可能有连续重复。</param>
    private static void AddLine(
        TransitDatabase database,
        ImportResult result,
        Dictionary<string, int> stopIdByName,
        HashSet<string> usedNames,
        string baseName,
        string firstBus,
        string lastBus,
        List<OsmStop> rawStops)
    {
        // 同一个站常常既有“停车位置”又有“站台”两个同名节点，连续同名的只留一个。
        List<OsmStop> stops = new List<OsmStop>();
        for (int i = 0; i < rawStops.Count; i++)
        {
            if (stops.Count == 0 || stops[stops.Count - 1].Name != rawStops[i].Name)
            {
                stops.Add(rawStops[i]);
            }
        }

        if (stops.Count < 2)
        {
            result.LinesUnusable++;
            return;
        }

        // 线路名带上起点站和终点站，上行下行就能区分开。
        string name = baseName + "（" + stops[0].Name + "→" + stops[stops.Count - 1].Name + "）";

        // 文件里偶尔有完全同名同方向的重复线路，后面的加上序号。
        string uniqueName = name;
        int suffix = 2;
        while (usedNames.Contains(uniqueName))
        {
            uniqueName = name + "#" + suffix;
            suffix++;
        }

        usedNames.Add(uniqueName);

        if (database.FindLineByName(uniqueName) != null)
        {
            result.LinesAlreadyExist++;
            return;
        }

        // 把每个站换成数据库里的站点编号，没有的就新建。
        int[] stopIds = new int[stops.Count];
        for (int i = 0; i < stops.Count; i++)
        {
            stopIds[i] = GetOrAddStop(database, result, stopIdByName, stops[i]);
        }

        // OpenStreetMap 没有站间时间，按两站的距离估算。
        int[] minutes = new int[stops.Count - 1];
        for (int i = 0; i < minutes.Length; i++)
        {
            minutes[i] = Geo.EstimateMinutes(
                stops[i].Latitude,
                stops[i].Longitude,
                stops[i + 1].Latitude,
                stops[i + 1].Longitude);
        }

        database.AddLine(uniqueName, firstBus, lastBus, stopIds, minutes);
        result.LinesAdded++;
    }

    /// <summary>
    /// 取站点编号：缓存里有就直接用，数据库里有同名站点就复用，都没有才新建。
    /// </summary>
    /// <param name="database">数据库。</param>
    /// <param name="result">导入统计。</param>
    /// <param name="stopIdByName">站名到站点编号的缓存。</param>
    /// <param name="stop">文件里的站点。</param>
    /// <returns>站点在数据库里的编号。</returns>
    private static int GetOrAddStop(
        TransitDatabase database,
        ImportResult result,
        Dictionary<string, int> stopIdByName,
        OsmStop stop)
    {
        if (stopIdByName.TryGetValue(stop.Name, out int cachedId))
        {
            return cachedId;
        }

        int id;
        Stop? existing = database.FindStopByName(stop.Name);
        if (existing != null)
        {
            id = existing.Id;
        }
        else
        {
            id = database.AddStop(stop.Name, stop.Latitude, stop.Longitude);
            result.StopsAdded++;
        }

        stopIdByName[stop.Name] = id;
        return id;
    }

    /// <summary>
    /// 从线路的标签里读首末班时间。标签的值形如“06:00-22:30”时才采用，否则保持默认值不变。
    /// </summary>
    /// <param name="relation">线路关系。</param>
    /// <param name="firstBus">首班车时间，读到了就被改写。</param>
    /// <param name="lastBus">末班车时间，读到了就被改写。</param>
    private static void ReadServiceHours(JsonElement relation, ref string firstBus, ref string lastBus)
    {
        // 不同的人把运营时间写在了不同的标签里，依次尝试。
        string[] keys = new string[] { "opening_hours", "interval", "duration" };
        for (int k = 0; k < keys.Length; k++)
        {
            string? value = GetTag(relation, keys[k]);
            if (value == null)
            {
                continue;
            }

            string[] parts = value.Split('-');
            if (parts.Length == 2
                && TimeOnly.TryParseExact(parts[0].Trim(), "HH:mm", out TimeOnly first)
                && TimeOnly.TryParseExact(parts[1].Trim(), "HH:mm", out TimeOnly last))
            {
                firstBus = first.ToString("HH:mm");
                lastBus = last.ToString("HH:mm");
                return;
            }
        }
    }

    /// <summary>
    /// 取元素的一个字符串属性。
    /// </summary>
    /// <param name="element">JSON 元素。</param>
    /// <param name="property">属性名。</param>
    /// <returns>属性值；属性不存在或不是字符串时返回 null。</returns>
    private static string? GetString(JsonElement element, string property)
    {
        if (element.TryGetProperty(property, out JsonElement value) && value.ValueKind == JsonValueKind.String)
        {
            return value.GetString();
        }

        return null;
    }

    /// <summary>
    /// 取元素的一个标签（tags 对象里的一项）。
    /// </summary>
    /// <param name="element">JSON 元素。</param>
    /// <param name="key">标签名。</param>
    /// <returns>标签值；没有这个标签时返回 null。</returns>
    private static string? GetTag(JsonElement element, string key)
    {
        if (element.TryGetProperty("tags", out JsonElement tags) && tags.ValueKind == JsonValueKind.Object)
        {
            return GetString(tags, key);
        }

        return null;
    }
}