using System.Text.Json;

namespace BusRoute.Core.Data;

/// <summary>
/// 批量导入的统一入口：自动识别文件是哪一种格式，再交给对应的导入代码。
/// </summary>
public static class DataImporter
{
    /// <summary>
    /// 导入一个 JSON 数据文件。支持两种格式：
    /// 本系统的线路文件（根对象里有 lines 数组），和 OpenStreetMap 的 Overpass 导出（根对象里有 elements 数组）。
    /// </summary>
    /// <param name="database">已打开的数据库。</param>
    /// <param name="path">文件路径。</param>
    /// <returns>导入统计。</returns>
    /// <exception cref="FileNotFoundException">文件不存在时抛出。</exception>
    /// <exception cref="JsonException">文件不是合法的 JSON 时抛出。</exception>
    /// <exception cref="InvalidDataException">文件是 JSON 但两种格式都不是时抛出。</exception>
    public static ImportResult Import(TransitDatabase database, string path)
    {
        byte[] bytes = File.ReadAllBytes(path);
        using JsonDocument document = JsonDocument.Parse(bytes);
        JsonElement root = document.RootElement;

        if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("lines", out _))
        {
            return LineFile.ImportDocument(database, root);
        }

        if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("elements", out _))
        {
            return OsmImporter.ImportDocument(database, root);
        }

        throw new InvalidDataException("不认识的文件格式：既不是线路文件，也不是 OpenStreetMap 导出文件。");
    }
}