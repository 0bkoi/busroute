using System;
using System.Collections.Generic;

using Avalonia.Media;

using BusRoute.Core;
using BusRoute.Core.Model;

namespace BusRoute.Gui.ViewModels;

/// <summary>
/// “站点”页上一个站点的详情：站名，以及经过它的线路。
/// </summary>
public class StopViewModel
{
    /// <summary>
    /// 由一个站点生成显示内容。
    /// </summary>
    /// <param name="service">公交服务。</param>
    /// <param name="stop">站点。</param>
    public StopViewModel(TransitService service, Stop stop)
    {
        Stop = stop;
        Name = stop.Name;

        // 把所有线路看一遍，站点序列里有这个站的就是经过它的线路。
        // 编号相同的线路（同一路车的两个方向）用同一种颜色，不同编号依次取下一种颜色。
        Lines = new List<LineLink>();
        Dictionary<string, Color> colorOfName = new Dictionary<string, Color>();
        foreach (Line line in service.Lines)
        {
            int index = Array.IndexOf(line.StopIds, stop.Id);
            if (index >= 0)
            {
                string name = LineViewModel.ShortName(line);
                if (!colorOfName.ContainsKey(name))
                {
                    colorOfName[name] = LineColors[colorOfName.Count % LineColors.Length];
                }

                string direction = "开往 " + service.GetStopName(line.StopIds[line.StopIds.Length - 1]);
                Lines.Add(new LineLink(line, name, direction, "第 " + (index + 1) + " 站", colorOfName[name]));
            }
        }

        SummaryText = Lines.Count == 0 ? "没有线路经过这个站" : "经过 " + Lines.Count + " 条线路（分方向计）";
    }

    /// <summary>
    /// 经过同一个站的各条线路依次使用的颜色。12 种在深色底上都看得清、互相也分得开；
    /// 一个站经过的线路编号一般不超过 12 个，超过时循环使用。
    /// </summary>
    public static readonly Color[] LineColors =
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

    /// <summary>对应的站点，地图突出显示它。</summary>
    public Stop Stop { get; }

    /// <summary>站名。</summary>
    public string Name { get; }

    /// <summary>有多少条线路经过。</summary>
    public string SummaryText { get; }

    /// <summary>经过这个站的线路。</summary>
    public List<LineLink> Lines { get; }
}

/// <summary>
/// 界面上一条可以点的线路：点了跳到“线路”页看这条线路。
/// </summary>
public class LineLink
{
    /// <summary>
    /// 创建一条可以点的线路。
    /// </summary>
    /// <param name="line">线路。</param>
    /// <param name="name">线路编号。</param>
    /// <param name="direction">开往哪里。</param>
    /// <param name="note">补充说明：这个站是线路的第几站。</param>
    /// <param name="color">这条线路在地图上的颜色。</param>
    public LineLink(Line line, string name, string direction, string note, Color color)
    {
        Color = color;
        Brush = new SolidColorBrush(color);
        Line = line;
        Name = name;
        Direction = direction;
        Note = note;
    }

    /// <summary>线路。</summary>
    public Line Line { get; }

    /// <summary>这条线路在地图上的颜色。</summary>
    public Color Color { get; }

    /// <summary>同一个颜色的画刷，面板上那一行左边的色条用它。</summary>
    public IBrush Brush { get; }

    /// <summary>线路编号，例如“D1路”。</summary>
    public string Name { get; }

    /// <summary>开往哪里。</summary>
    public string Direction { get; }

    /// <summary>补充说明。</summary>
    public string Note { get; }
}