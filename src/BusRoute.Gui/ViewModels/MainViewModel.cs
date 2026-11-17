using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using BusRoute.Core;
using BusRoute.Core.Model;
using BusRoute.Core.Routing;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BusRoute.Gui.ViewModels;

/// <summary>
/// 主窗口的视图模型：保存查询面板上的输入和结果，查询时调用 Core。
/// 界面（MainWindow.axaml）通过绑定读写这里的属性，属性一变界面自动刷新。
/// </summary>
public partial class MainViewModel : ViewModelBase
{
    /// <summary>输入框下拉列表里最多显示多少个候选站点。</summary>
    private const int MaxSuggestions = 30;

    /// <summary>公交服务，所有查询都通过它。</summary>
    private readonly TransitService _service;

    /// <summary>
    /// 创建主窗口的视图模型。
    /// </summary>
    /// <param name="service">公交服务。</param>
    public MainViewModel(TransitService service)
    {
        _service = service;
        Plans = new ObservableCollection<PlanViewModel>();
        StopSuggester = SuggestStops;
        LineSuggester = SuggestLines;
        StatusText = "共 " + service.Lines.Length + " 条线路，" + service.Stops.Length + " 个站点";
    }

    /// <summary>公交服务。地图控件用它取线路和站点。</summary>
    public TransitService Service
    {
        get { return _service; }
    }

    /// <summary>窗口底部显示的数据概况。</summary>
    public string StatusText { get; }

    /// <summary>起点输入框里的文字。</summary>
    [ObservableProperty]
    public partial string FromText { get; set; } = "";

    /// <summary>终点输入框里的文字。</summary>
    [ObservableProperty]
    public partial string ToText { get; set; } = "";

    /// <summary>提示信息：没有找到站点、没有可达路线等；没有要提示的内容时为空。</summary>
    [ObservableProperty]
    public partial string Message { get; set; } = "";

    /// <summary>直达线路的说明文字；还没查询时为空。</summary>
    [ObservableProperty]
    public partial string DirectText { get; set; } = "";

    /// <summary>当前在哪一页：0 是“路线”，1 是“线路”，2 是“站点”。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRouteTab), nameof(IsLineTab), nameof(IsStopTab))]
    [NotifyPropertyChangedFor(nameof(MapPlan), nameof(MapLine), nameof(MapStop))]
    public partial int TabIndex { get; set; }

    /// <summary>当前是不是“路线”页。</summary>
    public bool IsRouteTab
    {
        get { return TabIndex == 0; }
    }

    /// <summary>当前是不是“线路”页。</summary>
    public bool IsLineTab
    {
        get { return TabIndex == 1; }
    }

    /// <summary>当前是不是“站点”页。</summary>
    public bool IsStopTab
    {
        get { return TabIndex == 2; }
    }

    /// <summary>“线路”页搜索框里的文字。</summary>
    [ObservableProperty]
    public partial string LineText { get; set; } = "";

    /// <summary>“线路”页当前显示的线路；还没选时为 null。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MapLine))]
    public partial LineViewModel? LineDetail { get; set; }

    /// <summary>“站点”页搜索框里的文字。</summary>
    [ObservableProperty]
    public partial string StopText { get; set; } = "";

    /// <summary>“站点”页当前显示的站点；还没选时为 null。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MapStop))]
    public partial StopViewModel? StopDetail { get; set; }

    /// <summary>地图上要突出显示的方案：只有在“路线”页时才有。</summary>
    public PlanViewModel? MapPlan
    {
        get { return IsRouteTab ? SelectedPlan : null; }
    }

    /// <summary>地图上要突出显示的线路：只有在“线路”页时才有。</summary>
    public Line? MapLine
    {
        get { return IsLineTab ? LineDetail?.Line : null; }
    }

    /// <summary>地图上要突出显示的站点：只有在“站点”页时才有。</summary>
    public Stop? MapStop
    {
        get { return IsStopTab ? StopDetail?.Stop : null; }
    }

    /// <summary>右上角的显示设置面板是否展开。</summary>
    [ObservableProperty]
    public partial bool IsSettingsOpen { get; set; }

    /// <summary>显示设置，右上角的面板改它，地图读它。</summary>
    public MapSettings Settings { get; } = new MapSettings();

    /// <summary>
    /// 设置面板上点“恢复默认”时执行。
    /// </summary>
    [RelayCommand]
    private void ResetSettings()
    {
        Settings.Reset();
    }

    /// <summary>查出来的待选方案。</summary>
    public ObservableCollection<PlanViewModel> Plans { get; }

    /// <summary>用户当前选中的方案，下方的详情和地图上的高亮都跟着它变。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MapPlan))]
    public partial PlanViewModel? SelectedPlan { get; set; }

    /// <summary>交给“线路”页搜索框的“候选线路名从哪来”，指向 <see cref="SuggestLines"/>。</summary>
    public Func<string?, CancellationToken, Task<IEnumerable<object>>> LineSuggester { get; }

    /// <summary>
    /// 交给输入框的“候选站名从哪来”：指向下面的 <see cref="SuggestStops"/> 方法。
    /// 输入框控件要求以属性的形式提供这个函数。
    /// </summary>
    public Func<string?, CancellationToken, Task<IEnumerable<object>>> StopSuggester { get; }

    /// <summary>
    /// 输入框每次文字变化时调用：按已输入的文字查找站点，返回要显示在下拉列表里的站名。
    /// </summary>
    /// <param name="text">输入框里当前的文字。</param>
    /// <param name="cancellation">取消标记，这里的查找很快，用不到。</param>
    /// <returns>匹配的站名，最好的排在最前面。</returns>
    public Task<IEnumerable<object>> SuggestStops(string? text, CancellationToken cancellation)
    {
        IEnumerable<object> names = string.IsNullOrWhiteSpace(text)
            ? Array.Empty<object>()
            : _service.FindStops(text.Trim()).Take(MaxSuggestions).Select(stop => (object)stop.Name);
        return Task.FromResult(names);
    }

    /// <summary>
    /// “线路”页搜索框每次文字变化时调用：按已输入的文字查找线路，返回要显示在下拉列表里的线路名。
    /// </summary>
    /// <param name="text">搜索框里当前的文字。</param>
    /// <param name="cancellation">取消标记，用不到。</param>
    /// <returns>匹配的线路名，最好的排在最前面。</returns>
    public Task<IEnumerable<object>> SuggestLines(string? text, CancellationToken cancellation)
    {
        IEnumerable<object> names = string.IsNullOrWhiteSpace(text)
            ? Array.Empty<object>()
            : _service.FindLines(text.Trim()).Take(MaxSuggestions).Select(line => (object)line.Name);
        return Task.FromResult(names);
    }

    /// <summary>
    /// 按回车时执行：在哪一页，就做那一页的查询。
    /// </summary>
    [RelayCommand]
    private void Confirm()
    {
        if (IsRouteTab)
        {
            Search();
        }
        else if (IsLineTab)
        {
            PickLine(false);
        }
        else
        {
            PickStop(false);
        }
    }

    /// <summary>
    /// 按“线路”页搜索框里的文字找到一条线路并显示它。
    /// </summary>
    /// <param name="exactOnly">true 表示只有文字和某条线路的名字完全相同才算（从下拉列表里选了一项时用）；
    /// false 表示取匹配得最好的那条（按回车时用）。</param>
    public void PickLine(bool exactOnly)
    {
        string keyword = LineText.Trim();
        List<Line> matches = keyword.Length == 0 ? new List<Line>() : _service.FindLines(keyword);
        if (matches.Count > 0 && (!exactOnly || matches[0].Name == keyword))
        {
            ShowLine(matches[0]);
        }
    }

    /// <summary>
    /// 按“站点”页搜索框里的文字找到一个站点并显示它。
    /// </summary>
    /// <param name="exactOnly">含义同 <see cref="PickLine"/>。</param>
    public void PickStop(bool exactOnly)
    {
        string keyword = StopText.Trim();
        List<Stop> matches = keyword.Length == 0 ? new List<Stop>() : _service.FindStops(keyword);
        if (matches.Count > 0 && (!exactOnly || matches[0].Name == keyword))
        {
            ShowStop(matches[0].Id);
        }
    }

    /// <summary>
    /// 跳到“线路”页并显示一条线路。界面上所有能点的线路名都执行它。
    /// </summary>
    /// <param name="line">要显示的线路。</param>
    [RelayCommand]
    private void ShowLine(Line line)
    {
        LineDetail = new LineViewModel(_service, line);
        LineText = line.Name;
        TabIndex = 1;
    }

    /// <summary>
    /// 跳到“站点”页并显示一个站点。界面上所有能点的站名、地图上的站点圆点都执行它。
    /// </summary>
    /// <param name="stopId">要显示的站点的编号。</param>
    [RelayCommand]
    private void ShowStop(int stopId)
    {
        Stop? stop = Array.Find(_service.Stops, candidate => candidate.Id == stopId);
        if (stop == null)
        {
            return;
        }

        StopDetail = new StopViewModel(_service, stop);
        StopText = stop.Name;
        TabIndex = 2;
    }

    /// <summary>
    /// “站点”页上点“设为起点”时执行：把这个站填进起点，回到“路线”页，终点也填了就直接查询。
    /// </summary>
    [RelayCommand]
    private void UseAsFrom()
    {
        if (StopDetail != null)
        {
            FromText = StopDetail.Name;
            TabIndex = 0;
            SearchIfReady();
        }
    }

    /// <summary>
    /// “站点”页上点“设为终点”时执行。
    /// </summary>
    [RelayCommand]
    private void UseAsTo()
    {
        if (StopDetail != null)
        {
            ToText = StopDetail.Name;
            TabIndex = 0;
            SearchIfReady();
        }
    }

    /// <summary>
    /// 起点和终点都填了就查询，否则什么也不做。从下拉列表里选了一个站之后调用，省得再按一次回车。
    /// </summary>
    public void SearchIfReady()
    {
        if (!string.IsNullOrWhiteSpace(FromText) && !string.IsNullOrWhiteSpace(ToText))
        {
            Search();
        }
    }

    /// <summary>
    /// 按回车时执行：找到起点和终点对应的站点，算出待选方案。
    /// </summary>
    [RelayCommand]
    private void Search()
    {
        Plans.Clear();
        SelectedPlan = null;
        DirectText = "";
        Message = "";

        Stop? from = ResolveStop(FromText, "起点");
        Stop? to = from == null ? null : ResolveStop(ToText, "终点");
        if (from == null || to == null)
        {
            return;
        }

        // 输入的可能只是站名里的几个字，把输入框换成完整的站名，让用户看到实际用的是哪个站。
        FromText = from.Name;
        ToText = to.Name;

        if (from.Id == to.Id)
        {
            Message = "起点和终点是同一个站。";
            return;
        }

        List<PlanOption> options = _service.PlanAll(from.Id, to.Id);
        if (options.Count == 0)
        {
            // 题目要求：无法匹配到公交路线时给出提示。
            Message = "这两个站之间没有可以到达的公交路线。";
            return;
        }

        List<Line> direct = _service.FindDirectLines(from.Id, to.Id);
        DirectText = direct.Count == 0
            ? "没有直达线路，需要换乘"
            : "直达线路：" + string.Join("、", direct.Select(LineViewModel.ShortName).Distinct());

        foreach (PlanOption option in options)
        {
            Plans.Add(new PlanViewModel(_service, option));
        }

        SelectedPlan = Plans[0];
    }

    /// <summary>
    /// 点“交换”按钮时执行：起点和终点对调。
    /// </summary>
    [RelayCommand]
    private void Swap()
    {
        string oldFrom = FromText;
        FromText = ToText;
        ToText = oldFrom;
        SearchIfReady();
    }

    /// <summary>
    /// 把输入框里的文字变成一个站点：取匹配得最好的那个。
    /// </summary>
    /// <param name="text">输入框里的文字。</param>
    /// <param name="what">“起点”或“终点”，用在提示信息里。</param>
    /// <returns>找到的站点；没输入或者找不到时返回 null，并设置提示信息。</returns>
    private Stop? ResolveStop(string? text, string what)
    {
        string keyword = (text ?? "").Trim();
        if (keyword.Length == 0)
        {
            Message = "请输入" + what + "。";
            return null;
        }

        List<Stop> matches = _service.FindStops(keyword);
        if (matches.Count == 0)
        {
            Message = "没有找到名字里有“" + keyword + "”的站点。";
            return null;
        }

        return matches[0];
    }
}