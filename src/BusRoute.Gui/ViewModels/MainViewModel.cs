using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

using Avalonia.Threading;

using AvaloniaKit.Settings;

using BusRoute.Core;
using BusRoute.Core.Data;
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

        // 显示设置存在数据库旁边，测试时数据库换成临时文件，设置也跟着换，不会动到平时用的。
        string settingsFile = Path.Combine(Path.GetDirectoryName(AppData.DatabasePath)!, "display.json");
        Settings = JsonSettings.LoadAndTrack<DisplaySettings>(settingsFile);
        Query = JsonSettings.LoadAndTrack<QuerySettings>(Path.Combine(Path.GetDirectoryName(settingsFile)!, "query.json"));

        // 上次保存的速度和默认值不一样时，按保存的速度重新建图。
        _appliedSpeeds = Query.ToSpeeds();
        if (_appliedSpeeds != new TravelSpeeds())
        {
            _service.ChangeTimeSource(new StoredTravelTime(_appliedSpeeds));
        }

        // 规划设置变了：拖滑块时会连续变很多次，停下来 0.3 秒再处理（重新建图约 0.1 秒，不必每一下都做）。
        _queryTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        _queryTimer.Tick += (sender, e) =>
        {
            _queryTimer.Stop();
            ApplyQuerySettings();
        };
        Query.PropertyChanged += (sender, e) =>
        {
            OnPropertyChanged(nameof(QuerySummary));
            _queryTimer.Stop();
            _queryTimer.Start();
        };
        LineSuggester = SuggestLines;
        Account = new AccountViewModel(service, OnDataChanged);

        // 退出登录或者不再是管理员：正在编辑的内容直接放弃。
        Account.PropertyChanged += (sender, e) =>
        {
            if (e.PropertyName == nameof(AccountViewModel.IsAdmin) && !Account.IsAdmin)
            {
                StopEditor = null;
                LineEditor = null;
            }
        };
        StatusText = DataSummary();
    }

    /// <summary>账号和管理：登录、用户管理、数据管理。</summary>
    public AccountViewModel Account { get; }

    /// <summary>线路和站点数据的版本：导入、清空、编辑以后加 1，地图看到它变了就重新画全部线路。</summary>
    [ObservableProperty]
    public partial int DataVersion { get; set; }

    /// <summary>
    /// 数据概况，例如“共 1822 条线路，9496 个站点”。
    /// </summary>
    /// <returns>概况文字。</returns>
    private string DataSummary()
    {
        return "共 " + _service.Lines.Length + " 条线路，" + _service.Stops.Length + " 个站点";
    }

    /// <summary>
    /// 线路和站点数据变了（服务已经重新读过数据库）：之前的查询结果可能已经不对了，全部清掉；地图重画全部线路。
    /// </summary>
    private void OnDataChanged()
    {
        Plans.Clear();
        SelectedPlan = null;
        DirectText = "";
        Message = "";
        LineDetail = null;
        StopDetail = null;
        StatusText = DataSummary();
        DataVersion++;
    }

    /// <summary>公交服务。地图控件用它取线路和站点。</summary>
    public TransitService Service
    {
        get { return _service; }
    }

    /// <summary>窗口底部显示的数据概况。</summary>
    [ObservableProperty]
    public partial string StatusText { get; set; } = "";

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
    [NotifyPropertyChangedFor(nameof(MapLine), nameof(ShowLineDetail))]
    public partial LineViewModel? LineDetail { get; set; }

    /// <summary>正在新建或修改的线路（管理员）；没在编辑时为 null。编辑时“线路”页显示编辑区，地图上画编辑中的线路。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MapLine), nameof(ShowLineDetail))]
    public partial LineEditorViewModel? LineEditor { get; set; }

    /// <summary>“线路”页是否显示线路详情：选了线路，并且没在编辑。</summary>
    public bool ShowLineDetail
    {
        get { return LineDetail != null && LineEditor == null; }
    }

    /// <summary>
    /// 线路页上点“＋ 新建线路”：打开空的编辑区。
    /// </summary>
    [RelayCommand]
    private void NewLine()
    {
        OpenLineEditor(null);
    }

    /// <summary>
    /// 线路详情上点“✎ 编辑”：打开编辑区，改当前显示的线路。
    /// </summary>
    [RelayCommand]
    private void EditLine()
    {
        if (LineDetail != null)
        {
            OpenLineEditor(LineDetail.Line);
        }
    }

    /// <summary>
    /// 打开线路编辑区，并切到“线路”页。编辑中的线路一变，地图跟着重画；保存或删除以后重新读数据库、刷新界面，再显示保存的那条线路。
    /// </summary>
    /// <param name="line">要修改的线路；新建时为 null。</param>
    private void OpenLineEditor(Line? line)
    {
        LineEditorViewModel editor = new LineEditorViewModel(
            _service,
            line,
            savedId =>
            {
                LineEditor = null;
                _service.Reload();
                OnDataChanged();
                Line? saved = Array.Find(_service.Lines, candidate => candidate.Id == savedId);
                if (saved != null)
                {
                    ShowLine(saved);
                }
                else
                {
                    LineText = "";
                }
            },
            () => LineEditor = null);
        editor.Changed += () => OnPropertyChanged(nameof(MapLine));
        LineEditor = editor;
        TabIndex = 1;
    }

    /// <summary>“站点”页搜索框里的文字。</summary>
    [ObservableProperty]
    public partial string StopText { get; set; } = "";

    /// <summary>“站点”页当前显示的站点；还没选时为 null。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MapStop), nameof(ShowStopDetail))]
    public partial StopViewModel? StopDetail { get; set; }

    /// <summary>正在新建或修改的站点（管理员）；没在编辑时为 null。编辑时“站点”页显示编辑区，代替站点详情。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowStopDetail))]
    public partial StopEditorViewModel? StopEditor { get; set; }

    /// <summary>“站点”页是否显示站点详情：选了站点，并且没在编辑。</summary>
    public bool ShowStopDetail
    {
        get { return StopDetail != null && StopEditor == null; }
    }

    /// <summary>
    /// 站点页上点“＋ 新建站点”：打开空的编辑区，位置要在地图上选。
    /// </summary>
    [RelayCommand]
    private void NewStop()
    {
        OpenStopEditor(null, null);
    }

    /// <summary>
    /// 地图右键菜单里点“在这里新建站点”：打开编辑区，位置就是右键的地方。
    /// </summary>
    /// <param name="latitude">纬度。</param>
    /// <param name="longitude">经度。</param>
    public void NewStopAt(double latitude, double longitude)
    {
        OpenStopEditor(null, new GeoPoint(latitude, longitude));
    }

    /// <summary>
    /// 站点详情上点“✎ 编辑”：打开编辑区，改当前显示的站。
    /// </summary>
    [RelayCommand]
    private void EditStop()
    {
        if (StopDetail != null)
        {
            OpenStopEditor(StopDetail.Stop, null);
        }
    }

    /// <summary>
    /// 打开站点编辑区，并切到“站点”页。保存或删除以后重新读数据库、刷新界面，再显示保存的那个站。
    /// </summary>
    /// <param name="stop">要修改的站；新建时为 null。</param>
    /// <param name="location">新建时的初始位置；没有时为 null。</param>
    private void OpenStopEditor(Stop? stop, GeoPoint? location)
    {
        StopEditor = new StopEditorViewModel(
            _service,
            stop,
            location,
            savedId =>
            {
                StopEditor = null;
                _service.Reload();
                OnDataChanged();
                if (savedId >= 0)
                {
                    ShowStop(savedId);
                }
                else
                {
                    StopText = "";
                }
            },
            () => StopEditor = null);
        TabIndex = 2;
    }

    /// <summary>地图上要突出显示的方案：只有在“路线”页时才有。</summary>
    public PlanViewModel? MapPlan
    {
        get { return IsRouteTab ? SelectedPlan : null; }
    }

    /// <summary>地图上要突出显示的线路：只有在“线路”页时才有。</summary>
    public Line? MapLine
    {
        get { return !IsLineTab ? null : LineEditor != null ? LineEditor.Preview : LineDetail?.Line; }
    }

    /// <summary>地图上要突出显示的站点：只有在“站点”页时才有。</summary>
    public StopViewModel? MapStop
    {
        get { return IsStopTab ? StopDetail : null; }
    }

    /// <summary>“显示设置”小窗口是否打开。</summary>
    [ObservableProperty]
    public partial bool IsSettingsOpen { get; set; }

    /// <summary>“规划设置”小窗口是否打开。可以和显示设置同时开。</summary>
    [ObservableProperty]
    public partial bool IsQuerySettingsOpen { get; set; }

    /// <summary>规划设置（步行、车速、等车），右上角的“规划设置”面板改它。</summary>
    public QuerySettings Query { get; }

    /// <summary>“路线”页输入卡下面那一行：当前的规划设置摘要，点一下打开规划设置面板。</summary>
    public string QuerySummary
    {
        get
        {
            string modes = Query.UseBus && Query.UseMetro ? "公交 + 地铁"
                : Query.UseMetro ? "只坐地铁"
                : Query.UseBus ? "只坐公交"
                : "没选交通方式";
            return modes + " · 每段步行不超过 " + Query.MaxWalkMeters + " 米 · 规划设置 ▸";
        }
    }

    /// <summary>最近一次建图用的速度。规划设置里的速度和它不同时才重新建图。</summary>
    private TravelSpeeds _appliedSpeeds;

    /// <summary>规划设置停止变化 0.3 秒后才处理，见构造函数。</summary>
    private readonly DispatcherTimer _queryTimer;

    /// <summary>
    /// 规划设置变了以后执行：速度变了先重新建图；已经查过的话按新设置重新查。
    /// </summary>
    private void ApplyQuerySettings()
    {
        TravelSpeeds speeds = Query.ToSpeeds();
        if (speeds != _appliedSpeeds)
        {
            _appliedSpeeds = speeds;
            _service.ChangeTimeSource(new StoredTravelTime(speeds));
        }

        if (Plans.Count > 0 || Message.Length > 0)
        {
            SearchIfReady();
        }
    }

    /// <summary>
    /// 点“路线”页里的规划设置摘要时执行：打开规划设置面板。
    /// </summary>
    [RelayCommand]
    private void OpenQuerySettings()
    {
        IsQuerySettingsOpen = true;
    }

    /// <summary>显示设置，右上角的面板改它，地图读它。</summary>
    public DisplaySettings Settings { get; }

    /// <summary>站点页里鼠标正指着的那条线路，地图上突出它；没有指着时为 null。</summary>
    [ObservableProperty]
    public partial Line? HoveredLine { get; set; }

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
    /// 地图上右键点了一个站时的“从这里出发”：把它填进起点，回到“路线”页，终点也填了就直接查询。
    /// </summary>
    /// <param name="stopId">站点编号。</param>
    public void SetFrom(int stopId)
    {
        FromText = _service.GetStopName(stopId);
        TabIndex = 0;
        SearchIfReady();
    }

    /// <summary>
    /// 地图上右键点了一个站时的“到这里去”。
    /// </summary>
    /// <param name="stopId">站点编号。</param>
    public void SetTo(int stopId)
    {
        ToText = _service.GetStopName(stopId);
        TabIndex = 0;
        SearchIfReady();
    }

    /// <summary>
    /// 地图上右键点了空白处时的“从这里出发”：把这个位置写进起点输入框，形如“位置 32.08474, 118.90332”。
    /// </summary>
    /// <param name="latitude">纬度。</param>
    /// <param name="longitude">经度。</param>
    public void SetFromLocation(double latitude, double longitude)
    {
        FromText = LocationText(latitude, longitude);
        TabIndex = 0;
        SearchIfReady();
    }

    /// <summary>
    /// 地图上右键点了空白处时的“到这里去”。
    /// </summary>
    /// <param name="latitude">纬度。</param>
    /// <param name="longitude">经度。</param>
    public void SetToLocation(double latitude, double longitude)
    {
        ToText = LocationText(latitude, longitude);
        TabIndex = 0;
        SearchIfReady();
    }

    /// <summary>
    /// 一个位置写进输入框时的样子。
    /// </summary>
    /// <param name="latitude">纬度。</param>
    /// <param name="longitude">经度。</param>
    /// <returns>形如“位置 32.08474, 118.90332”。</returns>
    private static string LocationText(double latitude, double longitude)
    {
        return "位置 " + latitude.ToString("F5", CultureInfo.InvariantCulture) + ", "
            + longitude.ToString("F5", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// 找离某个位置最近的站点（地图上右键点空白处时用）。
    /// </summary>
    /// <param name="latitude">纬度（GCJ-02，和数据一致）。</param>
    /// <param name="longitude">经度（GCJ-02）。</param>
    /// <param name="meters">最近的站点离这里多少米。</param>
    /// <returns>最近的站点；一个有位置的站点都没有时返回 null。</returns>
    public Stop? FindNearestStop(double latitude, double longitude, out double meters)
    {
        Stop? nearest = null;
        meters = double.MaxValue;
        foreach (Stop stop in _service.Stops)
        {
            if (stop.Latitude == 0 && stop.Longitude == 0)
            {
                continue;
            }

            // 距离不远，把经纬度的差直接换算成米：纬度 1 度约 111 千米，经度 1 度还要乘纬度的余弦。
            double north = (stop.Latitude - latitude) * 111320;
            double east = (stop.Longitude - longitude) * 111320 * Math.Cos(latitude * Math.PI / 180);
            double distance = Math.Sqrt(north * north + east * east);
            if (distance < meters)
            {
                meters = distance;
                nearest = stop;
            }
        }

        return nearest;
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
    /// 按回车时执行：把起点和终点的输入变成站点或位置，算出待选方案。
    /// </summary>
    [RelayCommand]
    private void Search()
    {
        Plans.Clear();
        SelectedPlan = null;
        DirectText = "";
        Message = "";

        Place? from = ResolvePlace(FromText, "起点");
        Place? to = from == null ? null : ResolvePlace(ToText, "终点");
        if (from == null || to == null)
        {
            return;
        }

        // 输入的可能只是站名里的几个字，把输入框换成完整的站名，让用户看到实际用的是哪个站。
        FromText = from.Text;
        ToText = to.Text;

        if (!Query.UseBus && !Query.UseMetro)
        {
            Message = "公交和地铁至少要选一种，在规划设置里打开。";
            return;
        }

        if (from.Endpoint.IsStop && from.Endpoint.StopId == to.Endpoint.StopId)
        {
            Message = "起点和终点是同一个站。";
            return;
        }

        RouteOptions query = Query.ToRouteOptions();
        List<PlanOption> options = _service.PlanAll(from.Endpoint, to.Endpoint, query);
        if (options.Count == 0 && (NoStopNearby(from, "起点") || NoStopNearby(to, "终点")))
        {
            return;
        }

        if (options.Count == 0)
        {
            // 题目要求：无法匹配到公交路线时给出提示。
            Message = Query.MaxWalkMeters < TransitGraph.MaxWalkEdgeMeters
                ? "找不到可以到达的路线。可以在规划设置里把步行距离调大。"
                : "找不到可以到达的路线。";
            return;
        }

        // 直达线路只在起点终点都是站点时才有意义。
        if (from.Endpoint.IsStop && to.Endpoint.IsStop)
        {
            List<Line> direct = _service.FindDirectLines(from.Endpoint.StopId, to.Endpoint.StopId);
            DirectText = direct.Count == 0
                ? "没有直达线路"
                : "直达线路：" + string.Join("、", direct.Select(LineViewModel.ShortName).Distinct());
        }

        foreach (PlanOption option in options)
        {
            Plans.Add(new PlanViewModel(_service, option, from, to, query));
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
    /// 起点或终点是一个位置、而且步行范围内没有车站时，设置提示信息说明原因。
    /// </summary>
    /// <param name="place">起点或终点。</param>
    /// <param name="what">“起点”或“终点”。</param>
    /// <returns>确实是这个原因（已设置提示信息）返回 true。</returns>
    private bool NoStopNearby(Place place, string what)
    {
        if (place.Endpoint.IsStop)
        {
            return false;
        }

        Stop? nearest = FindNearestStop(place.Location.Latitude, place.Location.Longitude, out double meters);

        // 步行距离按直线距离乘 1.3 估算，和 Core 里一致。
        double walk = meters * Geo.DetourFactor;
        if (nearest == null || walk <= Query.MaxWalkMeters)
        {
            return false;
        }

        Message = what + "附近 " + Query.MaxWalkMeters + " 米内没有车站，最近的是" + nearest.Name
            + "（步行约 " + Math.Round(walk / 10) * 10 + " 米）。可以在规划设置里把步行距离调大。";
        return true;
    }

    /// <summary>
    /// 把输入框里的文字变成起点或终点：是两个数就当作经纬度（位置），否则按站名找，取匹配得最好的站。
    /// </summary>
    /// <param name="text">输入框里的文字。</param>
    /// <param name="what">“起点”或“终点”，用在提示信息里。</param>
    /// <returns>起点或终点；没输入或者找不到时返回 null，并设置提示信息。</returns>
    private Place? ResolvePlace(string? text, string what)
    {
        string keyword = (text ?? "").Trim();
        if (keyword.Length == 0)
        {
            Message = "请输入" + what + "。";
            return null;
        }

        if (TryParseLocation(keyword, out double latitude, out double longitude))
        {
            GeoPoint location = new GeoPoint(latitude, longitude);
            return new Place(Endpoint.AtLocation(location), "地图上的点", LocationText(latitude, longitude), location);
        }

        List<Stop> matches = _service.FindStops(keyword);
        if (matches.Count == 0)
        {
            Message = "没有找到名字里有“" + keyword + "”的站点。";
            return null;
        }

        Stop stop = matches[0];
        return new Place(Endpoint.AtStop(stop.Id), stop.Name, stop.Name, new GeoPoint(stop.Latitude, stop.Longitude));
    }

    /// <summary>
    /// 判断输入的是不是经纬度：两个数，用逗号（中英文都行）或空格隔开，前面可以有“位置”两个字。
    /// 第一个数大于 90 时当作“经度, 纬度”的顺序（从高德地图复制来的坐标是这个顺序）。
    /// </summary>
    /// <param name="text">输入的文字。</param>
    /// <param name="latitude">纬度。</param>
    /// <param name="longitude">经度。</param>
    /// <returns>是经纬度返回 true。</returns>
    public static bool TryParseLocation(string text, out double latitude, out double longitude)
    {
        latitude = 0;
        longitude = 0;
        Match match = Regex.Match(text, @"^\s*(位置)?\s*(-?\d+(?:\.\d+)?)\s*[,，\s]\s*(-?\d+(?:\.\d+)?)\s*$");
        if (!match.Success)
        {
            return false;
        }

        double first = double.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture);
        double second = double.Parse(match.Groups[3].Value, CultureInfo.InvariantCulture);
        if (Math.Abs(first) > 90)
        {
            (first, second) = (second, first);
        }

        if (Math.Abs(first) > 90 || Math.Abs(second) > 180)
        {
            return false;
        }

        latitude = first;
        longitude = second;
        return true;
    }
}