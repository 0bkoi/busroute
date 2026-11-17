using System.Collections.Generic;

using Avalonia.Media;

using BusRoute.Core;
using BusRoute.Core.Routing;

using CommunityToolkit.Mvvm.ComponentModel;

namespace BusRoute.Gui.ViewModels;

/// <summary>
/// 方案里的一段乘车（在一条线路上从上车坐到下车），整理成界面上直接显示的文字。
/// </summary>
public partial class SegmentViewModel : ViewModelBase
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

        Brush = new SolidColorBrush(color);

        // 时间线上的圆点：上车的站是实心的，换乘的站是白色空心的。
        NodeFill = isFirst ? Brush : Brushes.White;
        BoardText = names[0] + (isFirst ? " 上车" : " 换乘");
        LineName = segment.Line.Name.Split('(', '（')[0];
        LineDirection = "开往 " + service.GetStopName(segment.Line.StopIds[segment.Line.StopIds.Length - 1])
            + " · 首班 " + segment.Line.FirstBus + " 末班 " + segment.Line.LastBus;
        RideText = (segment.StopIds.Count - 1) + " 站 · " + segment.Minutes + " 分钟";
        AlightName = names[names.Count - 1];

        // 中间站：去掉上车站和下车站。
        MiddleStops = names.GetRange(1, names.Count - 2);
    }

    /// <summary>这一段的颜色。</summary>
    public IBrush Brush { get; }

    /// <summary>时间线上圆点的填充色。</summary>
    public IBrush NodeFill { get; }

    /// <summary>在哪上车，或者在哪换乘。</summary>
    public string BoardText { get; }

    /// <summary>线路编号，例如“D1路”。</summary>
    public string LineName { get; }

    /// <summary>线路的方向和首末班时间。</summary>
    public string LineDirection { get; }

    /// <summary>坐几站、多少分钟。</summary>
    public string RideText { get; }

    /// <summary>下车站的站名。</summary>
    public string AlightName { get; }

    /// <summary>上车站和下车站之间的中间站。</summary>
    public List<string> MiddleStops { get; }

    /// <summary>有没有中间站。只坐一站时没有，就不显示展开按钮。</summary>
    public bool HasMiddleStops
    {
        get { return MiddleStops.Count > 0; }
    }

    /// <summary>中间站是否展开显示。默认折叠，点一下“几站 · 几分钟”那一行展开。</summary>
    [ObservableProperty]
    public partial bool IsExpanded { get; set; }
}