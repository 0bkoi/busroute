using System.Collections.Generic;

using Avalonia.Media;

using BusRoute.Core;
using BusRoute.Core.Routing;

namespace BusRoute.Gui.ViewModels;

/// <summary>
/// 一个待选的乘车方案，整理成界面上直接显示的文字。
/// </summary>
public class PlanViewModel
{
    /// <summary>各段乘车依次使用的颜色，段数比颜色多时循环使用。地图上画路线时用同一组颜色。</summary>
    public static readonly Color[] SegmentColors =
    {
        Color.Parse("#4FC3F7"),
        Color.Parse("#FF8A65"),
        Color.Parse("#81C784"),
        Color.Parse("#BA68C8"),
        Color.Parse("#FFD54F"),
    };

    /// <summary>
    /// 由一个待选方案生成显示内容。
    /// </summary>
    /// <param name="service">公交服务，用来由站点编号查站名。</param>
    /// <param name="option">待选方案。</param>
    public PlanViewModel(TransitService service, PlanOption option)
    {
        Itinerary = option.Itinerary;
        Label = option.Label;
        TotalText = Itinerary.TotalMinutes + " 分钟";
        SummaryText = "换乘 " + Itinerary.TransferCount + " 次 · " + Itinerary.StopCount + " 站 · 等车 "
            + Itinerary.WaitMinutes + " 分钟";

        Segments = new List<SegmentViewModel>();
        List<string> lineNames = new List<string>();
        for (int i = 0; i < Itinerary.Segments.Count; i++)
        {
            RideSegment segment = Itinerary.Segments[i];
            Color color = SegmentColors[i % SegmentColors.Length];
            Segments.Add(new SegmentViewModel(service, segment, i == 0, color));

            // 线路全名带着起终点，太长；方案卡片上只显示括号前面的编号部分。
            lineNames.Add(segment.Line.Name.Split('(', '（')[0]);
        }

        LinesText = string.Join(" → ", lineNames);
    }

    /// <summary>Core 算出的乘车方案，地图画路线时用它。</summary>
    public Itinerary Itinerary { get; }

    /// <summary>标签，例如“时间最短”。</summary>
    public string Label { get; }

    /// <summary>预估总耗时。</summary>
    public string TotalText { get; }

    /// <summary>依次乘坐的线路，例如“D1路 → 28路”。</summary>
    public string LinesText { get; }

    /// <summary>换乘次数、站数、等车时间。</summary>
    public string SummaryText { get; }

    /// <summary>方案的各段乘车。</summary>
    public List<SegmentViewModel> Segments { get; }
}