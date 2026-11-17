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
    /// <param name="from">起点。</param>
    /// <param name="to">终点。</param>
    public PlanViewModel(TransitService service, PlanOption option, Place from, Place to)
    {
        Itinerary = option.Itinerary;
        From = from;
        To = to;

        // 选项卡地方小，用短一点的说法。
        ShortLabel = option.Label
            .Replace("时间最短", "最快")
            .Replace("换乘最少", "最少换乘")
            .Replace("站数最少", "最少站")
            .Replace(" / ", " · ");
        MinutesText = Itinerary.TotalMinutes + "′";
        TotalText = Itinerary.TotalMinutes + " 分钟";
        SummaryText = Itinerary.Segments.Count == 0
            ? "不用坐车，走过去就行"
            : "换乘 " + Itinerary.TransferCount + " 次 · " + Itinerary.StopCount + " 站";
        if (Itinerary.WalkMeters > 0)
        {
            SummaryText += " · 步行 " + Itinerary.WalkMeters + " 米";
        }

        Segments = new List<SegmentViewModel>();
        for (int i = 0; i < Itinerary.Segments.Count; i++)
        {
            Color color = SegmentColors[i % SegmentColors.Length];
            Segments.Add(new SegmentViewModel(service, Itinerary.Segments[i], i == 0, color));
        }

        // 换乘要走一段时，步行那一行写上从哪下车：“B 下车，步行约 390 米 · 5 分钟”。
        for (int i = 1; i < Segments.Count; i++)
        {
            if (Segments[i].HasWalkBefore)
            {
                Segments[i].WalkBeforeText = Segments[i - 1].Alight.Name + " 下车，" + Segments[i].WalkBeforeText;
            }
        }

        // 时间线的开头：起点不是上车站时（要先走一段，或者一段车都不坐），先写“从哪出发”。
        ShowOrigin = Segments.Count == 0 || Segments[0].HasWalkBefore;
        OriginText = "从 " + from.Name + " 出发";

        // 时间线的结尾：最后一段下车，然后可能还要走一段到终点。
        HasSegments = Segments.Count > 0;
        if (HasSegments)
        {
            SegmentViewModel last = Segments[Segments.Count - 1];
            Arrive = last.Alight;
            ArriveBrush = last.Brush;
        }
        else
        {
            Arrive = new StopLink(-1, "", "");
            ArriveBrush = Brushes.White;
        }

        HasFinalWalk = Itinerary.FinalWalkMeters > 0;
        FinalWalkText = SegmentViewModel.WalkText(Itinerary.FinalWalkMeters, Itinerary.FinalWalkMinutes);
        ShowDestination = HasFinalWalk || !HasSegments;
        DestinationText = "到达 " + to.Name;
    }

    /// <summary>起点。地图上画起点标记和第一段步行时用。</summary>
    public Place From { get; }

    /// <summary>终点。</summary>
    public Place To { get; }

    /// <summary>是否在时间线开头单独写一行“从哪出发”。</summary>
    public bool ShowOrigin { get; }

    /// <summary>“从哪出发”那一行的文字。</summary>
    public string OriginText { get; }

    /// <summary>有没有坐车。走过去就行的方案没有。</summary>
    public bool HasSegments { get; }

    /// <summary>下车以后还要不要走一段到终点。</summary>
    public bool HasFinalWalk { get; }

    /// <summary>最后一段步行的文字。</summary>
    public string FinalWalkText { get; }

    /// <summary>是否在时间线最后单独写一行“到达哪里”。</summary>
    public bool ShowDestination { get; }

    /// <summary>“到达哪里”那一行的文字。</summary>
    public string DestinationText { get; }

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
    public StopLink Arrive { get; }

    /// <summary>时间线最后一个圆点的颜色，和最后一段相同。</summary>
    public IBrush ArriveBrush { get; }
}