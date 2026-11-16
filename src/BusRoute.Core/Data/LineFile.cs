using System.Text.Json;

using BusRoute.Core.Model;

namespace BusRoute.Core.Data;

/// <summary>
/// 本系统自己的线路文件（JSON 格式）的读和写。文件的结构是：
/// <code>
/// { "lines": [ { "name": "线路名", "firstBus": "06:00", "lastBus": "22:00",
///                "stops": [ { "name": "站名", "lat": 纬度, "lon": 经度 }, ... ],
///                "minutesToNext": [ 相邻两站的分钟数, ... ] } ] }
/// </code>
/// 其中 minutesToNext 可以换成 metersToNext（相邻两站沿道路的米数），导入时按平均车速换算成分钟；
/// 两者都没有时按站点的经纬度估算。firstBus 和 lastBus 可以省略，省略时用默认值。
/// </summary>
public static class LineFile
{
    /// <summary>
    /// 导出：把数据库里的全部线路和它们经过的站点写成一个线路文件。
    /// </summary>
    /// <param name="database">已打开的数据库。</param>
    /// <param name="path">要写入的文件路径，已存在时会被覆盖。</param>
    /// <returns>写入的线路数。</returns>
    public static int Export(TransitDatabase database, string path)
    {
        // 先把站点按编号放进字典，写线路时由编号查站点。
        List<Stop> stops = database.GetStops();
        Dictionary<int, Stop> stopById = new Dictionary<int, Stop>();
        for (int i = 0; i < stops.Count; i++)
        {
            stopById[stops[i].Id] = stops[i];
        }

        List<Line> lines = database.GetLines();

        // 文件操作：创建文件，用 JSON 写入器一项一项地写。
        JsonWriterOptions options = new JsonWriterOptions();
        options.Indented = true;

        // 不把汉字转成 \uXXXX，这样文件用记事本打开也能看懂。
        options.Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping;

        using FileStream stream = File.Create(path);
        using Utf8JsonWriter writer = new Utf8JsonWriter(stream, options);

        writer.WriteStartObject();
        writer.WriteString("source", "公交路线自动化选择系统导出");
        writer.WriteStartArray("lines");

        for (int l = 0; l < lines.Count; l++)
        {
            Line line = lines[l];
            writer.WriteStartObject();
            writer.WriteString("name", line.Name);
            writer.WriteString("firstBus", line.FirstBus);
            writer.WriteString("lastBus", line.LastBus);

            writer.WriteStartArray("stops");
            for (int p = 0; p < line.StopIds.Length; p++)
            {
                Stop stop = stopById[line.StopIds[p]];
                writer.WriteStartObject();
                writer.WriteString("name", stop.Name);
                writer.WriteNumber("lat", stop.Latitude);
                writer.WriteNumber("lon", stop.Longitude);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();

            writer.WriteStartArray("minutesToNext");
            for (int p = 0; p < line.MinutesToNext.Length; p++)
            {
                writer.WriteNumberValue(line.MinutesToNext[p]);
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
        writer.WriteEndObject();
        return lines.Count;
    }

    /// <summary>
    /// 导入：读取一个线路文件，把其中的线路和站点写入数据库。
    /// 数据库里已有的同名站点会被复用，已有的同名线路会被跳过。
    /// </summary>
    /// <param name="database">已打开的数据库。</param>
    /// <param name="path">线路文件的路径。</param>
    /// <returns>导入统计。</returns>
    /// <exception cref="FileNotFoundException">文件不存在时抛出。</exception>
    /// <exception cref="JsonException">文件不是合法的 JSON 时抛出。</exception>
    /// <exception cref="InvalidDataException">文件是 JSON 但不是线路文件的格式时抛出。</exception>
    public static ImportResult Import(TransitDatabase database, string path)
    {
        byte[] bytes = File.ReadAllBytes(path);
        using JsonDocument document = JsonDocument.Parse(bytes);
        return ImportDocument(database, document.RootElement);
    }

    /// <summary>
    /// 把已经解析好的线路文件写入数据库。
    /// </summary>
    /// <param name="database">已打开的数据库。</param>
    /// <param name="root">JSON 文档的根元素。</param>
    /// <returns>导入统计。</returns>
    /// <exception cref="InvalidDataException">文档不是线路文件的格式时抛出。</exception>
    public static ImportResult ImportDocument(TransitDatabase database, JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object
            || !root.TryGetProperty("lines", out JsonElement lines)
            || lines.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidDataException("文件不是线路文件的格式：找不到 lines 数组。");
        }

        ImportResult result = new ImportResult();

        // 站名到站点编号的缓存，避免每次都查数据库。
        Dictionary<string, int> stopIdByName = new Dictionary<string, int>();

        database.BeginBatch();
        try
        {
            foreach (JsonElement line in lines.EnumerateArray())
            {
                ImportLine(database, result, stopIdByName, line);
            }
        }
        finally
        {
            // 即使中途出错，也把已经处理完的线路写进去并结束批量操作。
            database.CommitBatch();
        }

        return result;
    }

    /// <summary>
    /// 导入文件里的一条线路。
    /// </summary>
    /// <param name="database">数据库。</param>
    /// <param name="result">导入统计，这里会更新其中的计数。</param>
    /// <param name="stopIdByName">站名到站点编号的缓存。</param>
    /// <param name="line">文件里的一条线路。</param>
    private static void ImportLine(
        TransitDatabase database,
        ImportResult result,
        Dictionary<string, int> stopIdByName,
        JsonElement line)
    {
        string? name = GetString(line, "name");
        if (name == null
            || !line.TryGetProperty("stops", out JsonElement stopsElement)
            || stopsElement.ValueKind != JsonValueKind.Array)
        {
            result.LinesUnusable++;
            return;
        }

        // 读出站名和经纬度。
        List<string> names = new List<string>();
        List<double> latitudes = new List<double>();
        List<double> longitudes = new List<double>();
        foreach (JsonElement stop in stopsElement.EnumerateArray())
        {
            string? stopName = GetString(stop, "name");
            if (stopName == null)
            {
                result.LinesUnusable++;
                return;
            }

            names.Add(stopName.Trim());
            latitudes.Add(GetDouble(stop, "lat"));
            longitudes.Add(GetDouble(stop, "lon"));
        }

        if (names.Count < 2)
        {
            result.LinesUnusable++;
            return;
        }

        // 相邻两站的分钟数，三种来源按优先级取：文件里的分钟数、文件里的米数、经纬度估算。
        int[] minutes = new int[names.Count - 1];
        int[]? fileMinutes = GetIntArray(line, "minutesToNext", minutes.Length);
        int[]? fileMeters = GetIntArray(line, "metersToNext", minutes.Length);
        for (int i = 0; i < minutes.Length; i++)
        {
            if (fileMinutes != null)
            {
                minutes[i] = fileMinutes[i];
            }
            else if (fileMeters != null)
            {
                minutes[i] = Geo.MinutesFromMeters(fileMeters[i]);
            }
            else
            {
                minutes[i] = Geo.EstimateMinutes(latitudes[i], longitudes[i], latitudes[i + 1], longitudes[i + 1]);
            }
        }

        // 有的线路相邻两站同名（同一个站的两个站台），合并成一站，时间并入下一段。
        List<int> keptIndexes = new List<int>();
        List<int> keptMinutes = new List<int>();
        keptIndexes.Add(0);
        int carried = 0;
        for (int i = 1; i < names.Count; i++)
        {
            if (names[i] == names[keptIndexes[keptIndexes.Count - 1]])
            {
                carried += minutes[i - 1];
            }
            else
            {
                keptMinutes.Add(minutes[i - 1] + carried);
                keptIndexes.Add(i);
                carried = 0;
            }
        }

        if (keptIndexes.Count < 2)
        {
            result.LinesUnusable++;
            return;
        }

        if (database.FindLineByName(name) != null)
        {
            result.LinesAlreadyExist++;
            return;
        }

        // 把每个站换成数据库里的站点编号，没有的就新建。
        int[] stopIds = new int[keptIndexes.Count];
        for (int k = 0; k < keptIndexes.Count; k++)
        {
            int i = keptIndexes[k];
            if (!stopIdByName.TryGetValue(names[i], out int stopId))
            {
                Stop? existing = database.FindStopByName(names[i]);
                if (existing != null)
                {
                    stopId = existing.Id;
                }
                else
                {
                    stopId = database.AddStop(names[i], latitudes[i], longitudes[i]);
                    result.StopsAdded++;
                }

                stopIdByName[names[i]] = stopId;
            }

            stopIds[k] = stopId;
        }

        string firstBus = GetString(line, "firstBus") ?? OsmImporter.DefaultFirstBus;
        string lastBus = GetString(line, "lastBus") ?? OsmImporter.DefaultLastBus;

        try
        {
            database.AddLine(name, firstBus, lastBus, stopIds, keptMinutes.ToArray());
            result.LinesAdded++;
        }
        catch (ArgumentException)
        {
            // 文件里的站间时间不是正数等情况：这条线路不可用，继续导入其他线路。
            result.LinesUnusable++;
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
        if (element.ValueKind == JsonValueKind.Object
            && element.TryGetProperty(property, out JsonElement value)
            && value.ValueKind == JsonValueKind.String)
        {
            return value.GetString();
        }

        return null;
    }

    /// <summary>
    /// 取元素的一个数字属性。
    /// </summary>
    /// <param name="element">JSON 元素。</param>
    /// <param name="property">属性名。</param>
    /// <returns>属性值；属性不存在或不是数字时返回 0。</returns>
    private static double GetDouble(JsonElement element, string property)
    {
        if (element.ValueKind == JsonValueKind.Object
            && element.TryGetProperty(property, out JsonElement value)
            && value.ValueKind == JsonValueKind.Number)
        {
            return value.GetDouble();
        }

        return 0;
    }

    /// <summary>
    /// 取元素的一个整数数组属性，并检查长度。
    /// </summary>
    /// <param name="element">JSON 元素。</param>
    /// <param name="property">属性名。</param>
    /// <param name="expectedLength">期望的数组长度。</param>
    /// <returns>整数数组；属性不存在、长度不对或含有非数字时返回 null。</returns>
    private static int[]? GetIntArray(JsonElement element, string property, int expectedLength)
    {
        if (!element.TryGetProperty(property, out JsonElement array)
            || array.ValueKind != JsonValueKind.Array
            || array.GetArrayLength() != expectedLength)
        {
            return null;
        }

        int[] values = new int[expectedLength];
        int index = 0;
        foreach (JsonElement item in array.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Number)
            {
                return null;
            }

            // 文件里可能写成小数，四舍五入成整数。
            values[index] = (int)Math.Round(item.GetDouble());
            index++;
        }

        return values;
    }
}