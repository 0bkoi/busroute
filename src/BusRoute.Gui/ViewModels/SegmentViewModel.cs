using System.Collections.Generic;

using Avalonia.Media;

using BusRoute.Core;
using BusRoute.Core.Model;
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
        Line = segment.Line;
        Board = new StopLink(segment.StopIds[0], names[0], isFirst ? "上车" : "换乘");
        LineName = LineViewModel.ShortName(segment.Line);
        IsMetro = segment.Line.Mode == TransitMode.Metro;
        LineDirection = "开往 " + service.GetStopName(segment.Line.StopIds[segment.Line.StopIds.Length - 1])
            + " · 首班 " + segment.Line.FirstBus + " 末班 " + segment.Line.LastBus;
        RideText = (segment.StopIds.Count - 1) + " 站 · " + segment.Minutes + " 分钟";
        HasWalkBefore = segment.WalkMetersBefore > 0;
        WalkBeforeText = WalkText(segment.WalkMetersBefore, segment.WalkMinutesBefore);
        Alight = new StopLink(segment.StopIds[names.Count - 1], names[names.Count - 1], "下车");

        // 中间站：去掉上车站和下车站。
        MiddleStops = new List<StopLink>();
        for (int i = 1; i < names.Count - 1; i++)
        {
            MiddleStops.Add(new StopLink(segment.StopIds[i], names[i]));
        }
    }

    /// <summary>这一段坐的是不是地铁。时间线上地铁的线路名画成官方颜色的色块。</summary>
    public bool IsMetro { get; }

    /// <summary>上车前要不要先走一段。</summary>
    public bool HasWalkBefore { get; }

    /// <summary>上车前那一段步行的文字。换乘时由 <see cref="PlanViewModel"/> 在前面补上“在哪下车”。</summary>
    public string WalkBeforeText { get; set; }

    /// <summary>
    /// 一段步行的说明文字。
    /// </summary>
    /// <param name="meters">米数。</param>
    /// <param name="minutes">分钟数。</param>
    /// <returns>例如“步行约 390 米 · 5 分钟”。</returns>
    public static string WalkText(int meters, int minutes)
    {
        return "步行约 " + meters + " 米 · " + minutes + " 分钟";
    }

    /// <summary>这一段的颜色。</summary>
    public IBrush Brush { get; }

    /// <summary>时间线上圆点的填充色。</summary>
    public IBrush NodeFill { get; }

    /// <summary>在哪上车，或者在哪换乘。点站名可以跳到这个站。</summary>
    public StopLink Board { get; }

    /// <summary>坐的是哪条线路。点线路名可以跳到这条线路。</summary>
    public Line Line { get; }

    /// <summary>线路编号，例如“D1路”。</summary>
    public string LineName { get; }

    /// <summary>线路的方向和首末班时间。</summary>
    public string LineDirection { get; }

    /// <summary>坐几站、多少分钟。</summary>
    public string RideText { get; }

    /// <summary>在哪下车。</summary>
    public StopLink Alight { get; }

    /// <summary>上车站和下车站之间的中间站。</summary>
    public List<StopLink> MiddleStops { get; }

    /// <summary>有没有中间站。只坐一站时没有，就不显示展开按钮。</summary>
    public bool HasMiddleStops
    {
        get { return MiddleStops.Count > 0; }
    }

    /// <summary>地图正在回溯这一段乘车时，在时间轴上标亮它。</summary>
    [ObservableProperty]
    public partial bool IsBacktracking { get; set; }

    /// <summary>中间站是否展开显示。默认折叠，点一下“几站 · 几分钟”那一行展开。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MiddleHeight))]
    public partial bool IsExpanded { get; set; }

    /// <summary>
    /// 中间站列表的高度上限：折叠时是 0，展开时是“行数 × 每行高度”。
    /// 界面给这个高度加了过渡动画，所以列表是滑开、滑上的，不是突然出现。
    /// </summary>
    public double MiddleHeight
    {
        get { return IsExpanded ? MiddleStops.Count * MiddleRowHeight : 0; }
    }

    /// <summary>中间站列表每一行的高度，界面上每一行也按这个高度画。</summary>
    public const double MiddleRowHeight = 22;
}