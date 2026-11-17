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
    /// <summary>公交服务，回放搜索过程时用它重新搜一次。</summary>
    private readonly TransitService _service;

    /// <summary>算出这个方案时用的查询条件。</summary>
    private readonly RouteOptions _searchOptions;

    /// <summary>搜索过程，第一次用到时才算。</summary>
    private List<SettledStop>? _searchOrder;

    /// <summary>
    /// 由一个待选方案生成显示内容。
    /// </summary>
    /// <param name="service">公交服务，用来由站点编号查站名。</param>
    /// <param name="option">待选方案。</param>
    /// <param name="from">起点。</param>
    /// <param name="to">终点。</param>
    /// <param name="query">查询条件（策略不用管，按算出这个方案的策略来）。回放搜索过程时用。</param>
    public PlanViewModel(TransitService service, PlanOption option, Place from, Place to, RouteOptions query)
    {
        _service = service;
        _searchOptions = query with { Strategy = option.Strategy };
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

        // 各段的颜色：地铁用官方颜色，公交依次取调色板里的颜色。地图上画这个方案时用同一组颜色。
        Colors = new Color[Itinerary.Segments.Count];
        Segments = new List<SegmentViewModel>();
        for (int i = 0; i < Itinerary.Segments.Count; i++)
        {
            Colors[i] = LineColors.Of(Itinerary.Segments[i].Line, i);
            Segments.Add(new SegmentViewModel(service, Itinerary.Segments[i], i == 0, Colors[i]));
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

    /// <summary>各段乘车的颜色，和 <see cref="Segments"/> 一一对应。</summary>
    public Color[] Colors { get; }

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

    /// <summary>
    /// 算出这个方案的搜索过程：各个站按被搜到的先后排好，地图上用来播放“水漫”动画。
    /// 第一次用到时按同样的条件重新搜一次（几十毫秒），之后直接用。
    /// </summary>
    public List<SettledStop> SearchOrder
    {
        get { return _searchOrder ??= _service.TraceSearch(From.Endpoint, To.Endpoint, _searchOptions); }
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
    public StopLink Arrive { get; }

    /// <summary>时间线最后一个圆点的颜色，和最后一段相同。</summary>
    public IBrush ArriveBrush { get; }
}