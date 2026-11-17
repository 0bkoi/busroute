using System.Collections.Generic;

using Avalonia.Media;

using BusRoute.Core;
using BusRoute.Core.Routing;

namespace BusRoute.Gui.ViewModels;

/// <summary>
/// 方案里的一段乘车（在一条线路上从上车坐到下车），整理成界面上直接显示的文字。
/// </summary>
public class SegmentViewModel
{
    /// <summary>
    /// 由一段乘车生成显示内容。
    /// </summary>
    /// <param name="service">公交服务，用来由站点编号查站名。</param>
    /// <param name="segment">一段乘车。</param>
    /// <param name="isFirst">是不是方案里的第一段；不是第一段就说明这里发生了换乘。</param>
    /// <param name="color">这一段的颜色，和地图上这一段的颜色相同。</param>
    public SegmentViewModel(TransitService service, RideSegment segment, bool isFirst, Color color)
    {
        List<string> names = new List<string>();
        foreach (int stopId in segment.StopIds)
        {
            names.Add(service.GetStopName(stopId));
        }

        string boardAt = names[0];
        Brush = new SolidColorBrush(color);
        LineName = segment.Line.Name;
        ActionText = isFirst ? "从 " + boardAt + " 上车" : "在 " + boardAt + " 换乘";
        RideText = "坐 " + (segment.StopIds.Count - 1) + " 站 · 约 " + segment.Minutes + " 分钟";
        BusTimeText = "首班 " + segment.Line.FirstBus + "  末班 " + segment.Line.LastBus;
        StopsText = string.Join(" → ", names);
        ArriveText = "到 " + names[names.Count - 1] + " 下车";
    }

    /// <summary>这一段的颜色。</summary>
    public IBrush Brush { get; }

    /// <summary>线路名。</summary>
    public string LineName { get; }

    /// <summary>在哪上车，或者在哪换乘。</summary>
    public string ActionText { get; }

    /// <summary>坐几站、约多少分钟。</summary>
    public string RideText { get; }

    /// <summary>这条线路的首末班时间。</summary>
    public string BusTimeText { get; }

    /// <summary>依次经过的站名。</summary>
    public string StopsText { get; }

    /// <summary>在哪下车。</summary>
    public string ArriveText { get; }
}