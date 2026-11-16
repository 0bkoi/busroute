namespace BusRoute.Core.Data;

/// <summary>
/// 一次批量导入的统计结果。
/// </summary>
public class ImportResult
{
    /// <summary>新增的站点数。</summary>
    public int StopsAdded { get; set; }

    /// <summary>新增的线路数（上行和下行各算一条）。</summary>
    public int LinesAdded { get; set; }

    /// <summary>因为数据库里已有同名线路而跳过的线路数。</summary>
    public int LinesAlreadyExist { get; set; }

    /// <summary>因为有名字的站点不足两个而无法使用的线路数。</summary>
    public int LinesUnusable { get; set; }
}