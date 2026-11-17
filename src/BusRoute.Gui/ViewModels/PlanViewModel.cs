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

        // 选项卡地方小，用短一点的说法。
        ShortLabel = option.Label
            .Replace("时间最短", "最快")
            .Replace("换乘最少", "最少换乘")
            .Replace("站数最少", "最少站")
            .Replace(" / ", " · ");
        MinutesText = Itinerary.TotalMinutes + "′";
        TotalText = Itinerary.TotalMinutes + " 分钟";
        SummaryText = "换乘 " + Itinerary.TransferCount + " 次 · " + Itinerary.StopCount + " 站";

        Segments = new List<SegmentViewModel>();
        for (int i = 0; i < Itinerary.Segments.Count; i++)
        {
            Color color = SegmentColors[i % SegmentColors.Length];
            Segments.Add(new SegmentViewModel(service, Itinerary.Segments[i], i == 0, color));
        }

        SegmentViewModel last = Segments[Segments.Count - 1];
        ArriveText = last.AlightName + " 下车";
        ArriveBrush = last.Brush;
    }

    /// <summary>Core 算出的乘车方案，地图画路线时用它。</summary>
    public Itinerary Itinerary { get; }

    /// <summary>选项卡上的短标签，例如“最快”。</summary>
    public string ShortLabel { get; }

    /// <summary>选项卡上的分钟数，例如“86′”。</summary>
    public string MinutesText { get; }

    /// <summary>预估总耗时。</summary>
    public string TotalText { get; }

    /// <summary>换乘次数和站数。</summary>
    public string SummaryText { get; }

    /// <summary>方案的各段乘车。</summary>
    public List<SegmentViewModel> Segments { get; }

    /// <summary>时间线最后一行：在哪下车。</summary>
    public string ArriveText { get; }

    /// <summary>时间线最后一个圆点的颜色，和最后一段相同。</summary>
    public IBrush ArriveBrush { get; }
}