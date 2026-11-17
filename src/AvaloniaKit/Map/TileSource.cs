namespace AvaloniaKit.Map;

/// <summary>
/// 一种瓦片底图从哪里下载、怎么处理。用 <see cref="OpenStreetMap"/> 或 <see cref="Carto"/> 创建。
/// </summary>
public sealed class TileSource
{
    /// <summary>
    /// 创建一种瓦片来源。
    /// </summary>
    /// <param name="name">名字，也是硬盘缓存的子目录名，不同来源的瓦片分开放。</param>
    /// <param name="urlTemplate">下载地址，其中 {z}、{x}、{y} 会换成缩放级别、列、行。</param>
    /// <param name="attribution">界面上要标注的来源。</param>
    /// <param name="maxConnections">同时最多下载几张。</param>
    /// <param name="darken">取回来以后是否调成深色（原图是浅色时用）。</param>
    /// <param name="maxLevel">有瓦片的最大缩放级别。</param>
    public TileSource(string name, string urlTemplate, string attribution, int maxConnections, bool darken, int maxLevel = 18)
    {
        Name = name;
        UrlTemplate = urlTemplate;
        Attribution = attribution;
        MaxConnections = maxConnections;
        Darken = darken;
        MaxLevel = maxLevel;
    }

    /// <summary>名字，也是硬盘缓存的子目录名。</summary>
    public string Name { get; }

    /// <summary>下载地址模板。</summary>
    public string UrlTemplate { get; }

    /// <summary>界面上要标注的来源。使用这些底图的条件就是标注来源。</summary>
    public string Attribution { get; }

    /// <summary>同时最多下载几张。</summary>
    public int MaxConnections { get; }

    /// <summary>取回来以后是否调成深色。</summary>
    public bool Darken { get; }

    /// <summary>有瓦片的最大缩放级别。</summary>
    public int MaxLevel { get; }

    /// <summary>
    /// OpenStreetMap 的标准底图。它是浅色的，这里设成取回来后调成深色。
    /// 这个服务是公益性质的，要求每个程序最多同时开两个连接，不要批量预先下载。
    /// </summary>
    /// <returns>瓦片来源。</returns>
    public static TileSource OpenStreetMap()
    {
        return new TileSource(
            "osm", "https://tile.openstreetmap.org/{z}/{x}/{y}.png", "底图 © OpenStreetMap contributors", 2, true);
    }

    /// <summary>
    /// CARTO 的底图（数据同样来自 OpenStreetMap），需要在 CARTO 申请密钥。
    /// </summary>
    /// <param name="key">密钥。</param>
    /// <param name="style">样式名，例如深色的 dark_all、浅色的 light_all、彩色的 voyager。</param>
    /// <returns>瓦片来源。</returns>
    public static TileSource Carto(string key, string style = "dark_all")
    {
        // 默认的深色样式就叫 carto，其他样式在后面加上样式名，各自的缓存分开放。
        return new TileSource(
            style == "dark_all" ? "carto" : "carto-" + style,
            "https://basemaps.cartocdn.com/rastertiles/" + style + "/{z}/{x}/{y}.png?key=" + Uri.EscapeDataString(key),
            "底图 © OpenStreetMap contributors © CARTO",
            6,
            false);
    }

    /// <summary>
    /// 算出一张瓦片的下载地址。
    /// </summary>
    /// <param name="level">缩放级别。</param>
    /// <param name="x">列。</param>
    /// <param name="y">行。</param>
    /// <returns>下载地址。</returns>
    public string UrlOf(int level, int x, int y)
    {
        return UrlTemplate.Replace("{z}", level.ToString()).Replace("{x}", x.ToString()).Replace("{y}", y.ToString());
    }
}