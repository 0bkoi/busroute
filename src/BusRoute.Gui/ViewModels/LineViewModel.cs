using System.Collections.Generic;

using BusRoute.Core;
using BusRoute.Core.Model;

namespace BusRoute.Gui.ViewModels;

/// <summary>
/// “线路”页上一条线路的详情，整理成界面上直接显示的文字。
/// </summary>
public class LineViewModel
{
    /// <summary>
    /// 由一条线路生成显示内容。
    /// </summary>
    /// <param name="service">公交服务，用来查站名和找反方向的线路。</param>
    /// <param name="line">线路。</param>
    public LineViewModel(TransitService service, Line line)
    {
        Line = line;
        Name = ShortName(line);

        int last = line.StopIds.Length - 1;
        Direction = service.GetStopName(line.StopIds[0]) + " → " + service.GetStopName(line.StopIds[last]);
        TimesText = "首班 " + line.FirstBus + " · 末班 " + line.LastBus;

        // 站点列表：每个站右边写上从起点站开到这里要多少分钟。
        Stops = new List<StopLink>();
        int minutes = 0;
        for (int i = 0; i <= last; i++)
        {
            string note = i == 0 ? "起点站" : minutes + "′";
            Stops.Add(new StopLink(line.StopIds[i], service.GetStopName(line.StopIds[i]), note));
            if (i < last)
            {
                minutes += line.MinutesToNext[i];
            }
        }

        SummaryText = line.StopIds.Length + " 站 · 全程约 " + minutes + " 分钟";

        // 反方向：线路编号相同的另一条线路（数据里每个方向是单独的一条线路）。
        foreach (Line other in service.Lines)
        {
            if (other.Id != line.Id && ShortName(other) == Name)
            {
                Reverse = other;
                break;
            }
        }
    }

    /// <summary>对应的线路，地图突出显示它。</summary>
    public Line Line { get; }

    /// <summary>线路编号，例如“D1路”。</summary>
    public string Name { get; }

    /// <summary>从哪开到哪。</summary>
    public string Direction { get; }

    /// <summary>首末班时间。</summary>
    public string TimesText { get; }

    /// <summary>站数和全程时间。</summary>
    public string SummaryText { get; }

    /// <summary>沿途的站点，按行驶顺序。</summary>
    public List<StopLink> Stops { get; }

    /// <summary>反方向的线路；没有时为 null。</summary>
    public Line? Reverse { get; }

    /// <summary>有没有反方向的线路，决定“看反方向”按钮显不显示。</summary>
    public bool HasReverse
    {
        get { return Reverse != null; }
    }

    /// <summary>
    /// 线路编号：线路全名里括号前面的部分。全名形如“D1路(南京邮电大学--中保村)”。
    /// </summary>
    /// <param name="line">线路。</param>
    /// <returns>例如“D1路”。</returns>
    public static string ShortName(Line line)
    {
        return line.Name.Split('(', '（')[0];
    }
}