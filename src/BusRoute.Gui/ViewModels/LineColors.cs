using Avalonia.Media;

using BusRoute.Core.Model;

namespace BusRoute.Gui.ViewModels;

/// <summary>
/// 线路用什么颜色画：地铁用官方颜色（数据里带的），公交没有官方颜色，从调色板里依次取。
/// 时间线、站点页和地图都从这里取颜色，所以同一条线路在各处颜色一致。
/// </summary>
public static class LineColors
{
    /// <summary>
    /// 调色板：12 种在深色底上都看得清、互相也分得开的颜色，用完了循环使用。
    /// 方案里的各段乘车依次取前几种。
    /// </summary>
    public static readonly Color[] Palette =
    {
        Color.Parse("#4FC3F7"),
        Color.Parse("#FF8A65"),
        Color.Parse("#81C784"),
        Color.Parse("#BA68C8"),
        Color.Parse("#FFD54F"),
        Color.Parse("#F06292"),
        Color.Parse("#4DB6AC"),
        Color.Parse("#9575CD"),
        Color.Parse("#AED581"),
        Color.Parse("#FFB74D"),
        Color.Parse("#64B5F6"),
        Color.Parse("#E57373"),
    };

    /// <summary>
    /// 一条线路的颜色：有官方颜色就用官方颜色，没有就从调色板里取第 index 种。
    /// </summary>
    /// <param name="line">线路。</param>
    /// <param name="index">没有官方颜色时用调色板里的第几种（超过长度时循环）。</param>
    /// <returns>颜色。</returns>
    public static Color Of(Line line, int index)
    {
        if (line.Color.Length > 0 && Color.TryParse(line.Color, out Color official))
        {
            return official;
        }

        return Palette[index % Palette.Length];
    }
}