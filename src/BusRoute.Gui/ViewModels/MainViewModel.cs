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

    /// <summary>地图上是否显示站点的圆点和站名，对应右上角的开关。</summary>
    [ObservableProperty]
    public partial bool ShowStops { get; set; } = true;

    /// <summary>查出来的待选方案。</summary>
    public ObservableCollection<PlanViewModel> Plans { get; }

    /// <summary>用户当前选中的方案，下方的详情和地图上的高亮都跟着它变。</summary>
    [ObservableProperty]
    public partial PlanViewModel? SelectedPlan { get; set; }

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
            : "直达线路：" + string.Join("、", direct.Select(line => line.Name.Split('(', '（')[0]).Distinct());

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