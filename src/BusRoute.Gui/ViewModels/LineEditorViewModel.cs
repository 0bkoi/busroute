using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Text.RegularExpressions;

using BusRoute.Core;
using BusRoute.Core.Model;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BusRoute.Gui.ViewModels;

/// <summary>
/// 新建或修改一条线路（管理员）。“线路”页在编辑时显示它，代替线路详情；地图上实时画出正在编辑的线路。
/// <para>
/// 站点序列：每行可以上移、下移、去掉；打开“在地图上点站追加”后，在地图上点一个站，就插到选中那一行后面（没选中就加到最后）。
/// 站间时间：题目要求录入线路时带上每两站之间的预估时间。每行可以改；新出现的相邻两站按距离自动估算，改过的会记住。
/// 点“保存”才写进数据库并重新建图。
/// </para>
/// </summary>
public partial class LineEditorViewModel : ViewModelBase
{
    /// <summary>公交服务，通过它读写数据库、查站点。</summary>
    private readonly TransitService _service;

    /// <summary>正在修改的线路；新建时为 null。</summary>
    private readonly Line? _original;

    /// <summary>保存或删除以后调用：参数是要接着显示的线路编号（删除了是 -1）。</summary>
    private readonly Action<int> _saved;

    /// <summary>点“取消”以后调用。</summary>
    private readonly Action _cancelled;

    /// <summary>
    /// 已知的站间时间：(出发站, 到达站) → 分钟数。原来线路上的和管理员改过的都在这里；
    /// 站点顺序变了以后，相邻两站在这里查得到就用它，查不到就按距离估算。
    /// </summary>
    private readonly Dictionary<(int From, int To), int> _knownMinutes = new Dictionary<(int From, int To), int>();

    /// <summary>
    /// 创建线路编辑器。
    /// </summary>
    /// <param name="service">公交服务。</param>
    /// <param name="line">要修改的线路；新建时为 null。</param>
    /// <param name="saved">保存或删除以后调用，参数是要接着显示的线路编号（删除了是 -1）。</param>
    /// <param name="cancelled">点“取消”以后调用。</param>
    public LineEditorViewModel(TransitService service, Line? line, Action<int> saved, Action cancelled)
    {
        _service = service;
        _original = line;
        _saved = saved;
        _cancelled = cancelled;
        Name = line?.Name ?? "";
        FirstBus = line?.FirstBus ?? "06:00";
        LastBus = line?.LastBus ?? "22:00";
        IsMetro = line?.Mode == TransitMode.Metro;
        Stops = new ObservableCollection<LineStopRow>();

        if (line != null)
        {
            for (int i = 0; i < line.StopIds.Length; i++)
            {
                if (i < line.MinutesToNext.Length)
                {
                    _knownMinutes[(line.StopIds[i], line.StopIds[i + 1])] = line.MinutesToNext[i];
                }

                Stops.Add(new LineStopRow(this, line.StopIds[i], service.GetStopName(line.StopIds[i])));
            }
        }

        Refresh();
    }

    /// <summary>站点序列或者某段时间变了（地图要重画预览）。</summary>
    public event Action? Changed;

    /// <summary>是不是修改已有的线路（只有这时才能删除）。</summary>
    public bool IsExisting
    {
        get { return _original != null; }
    }

    /// <summary>编辑区的标题。</summary>
    public string Title
    {
        get { return _original == null ? "新建线路" : "编辑线路"; }
    }

    /// <summary>线路名。</summary>
    [ObservableProperty]
    public partial string Name { get; set; }

    /// <summary>首班车时间，格式 06:00。</summary>
    [ObservableProperty]
    public partial string FirstBus { get; set; }

    /// <summary>末班车时间，格式 22:00。</summary>
    [ObservableProperty]
    public partial string LastBus { get; set; }

    /// <summary>是不是地铁线路（决定车速和等车时间）。</summary>
    [ObservableProperty]
    public partial bool IsMetro { get; set; }

    /// <summary>依次经过的站，每行一个。</summary>
    public ObservableCollection<LineStopRow> Stops { get; }

    /// <summary>选中的那一行：在地图上点站时插到它后面。</summary>
    [ObservableProperty]
    public partial LineStopRow? SelectedStop { get; set; }

    /// <summary>是否正在“在地图上点站追加”：这时在地图上点站点，就加进线路，而不是跳到站点页。</summary>
    [ObservableProperty]
    public partial bool IsPickingStops { get; set; }

    /// <summary>站数和总时间的小结。</summary>
    [ObservableProperty]
    public partial string SummaryText { get; set; } = "";

    /// <summary>提示，比如“线路名不能为空”。</summary>
    [ObservableProperty]
    public partial string Message { get; set; } = "";

    /// <summary>删除按钮是否已经点过一次，正在等确认。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DeleteText))]
    public partial bool IsConfirmingDelete { get; set; }

    /// <summary>删除按钮上的字。</summary>
    public string DeleteText
    {
        get { return IsConfirmingDelete ? "确定删除？再点一次" : "删除这条线路"; }
    }

    /// <summary>
    /// 地图上画的预览：按现在的站点序列临时拼成的一条线路；不到两站时为 null。
    /// 站点顺序没变时沿用原来沿道路的形状，变了就把站直接连起来。
    /// </summary>
    public Line? Preview
    {
        get
        {
            if (Stops.Count < 2)
            {
                return null;
            }

            int[] stopIds = Stops.Select(row => row.StopId).ToArray();
            bool sameStops = _original != null && _original.StopIds.SequenceEqual(stopIds);
            return new Line(
                _original?.Id ?? -1,
                Name,
                FirstBus,
                LastBus,
                stopIds,
                Stops.Take(Stops.Count - 1).Select(row => row.Minutes).ToArray(),
                sameStops ? _original!.Path : null,
                sameStops ? _original!.StopPoints : null,
                IsMetro ? TransitMode.Metro : TransitMode.Bus,
                _original?.Color ?? "");
        }
    }

    /// <summary>
    /// 在地图上点了一个站（正在“点站追加”时）：插到选中那一行后面，没选中就加到最后；新加的那一行变成选中，接着点就接着往后加。
    /// 和前一站或后一站相同的站不加（同一个站连着出现没有意义）。
    /// </summary>
    /// <param name="stopId">站点编号。</param>
    public void AddStop(int stopId)
    {
        int index = SelectedStop == null ? Stops.Count : Stops.IndexOf(SelectedStop) + 1;
        bool sameAsPrevious = index > 0 && Stops[index - 1].StopId == stopId;
        bool sameAsNext = index < Stops.Count && Stops[index].StopId == stopId;
        if (sameAsPrevious || sameAsNext)
        {
            return;
        }

        LineStopRow row = new LineStopRow(this, stopId, _service.GetStopName(stopId));
        Stops.Insert(index, row);
        SelectedStop = row;
        Refresh();
    }

    /// <summary>
    /// 管理员改了某一行到下一站的分钟数：记下来，之后站点顺序再变，这两站之间还用这个时间。
    /// </summary>
    /// <param name="row">那一行。</param>
    internal void OnMinutesEdited(LineStopRow row)
    {
        int index = Stops.IndexOf(row);
        if (index >= 0 && index < Stops.Count - 1)
        {
            _knownMinutes[(row.StopId, Stops[index + 1].StopId)] = row.Minutes;
        }

        UpdateSummary();
        Changed?.Invoke();
    }

    /// <summary>
    /// 把一行上移一位。
    /// </summary>
    /// <param name="row">那一行。</param>
    [RelayCommand]
    private void MoveUp(LineStopRow row)
    {
        int index = Stops.IndexOf(row);
        if (index > 0)
        {
            Stops.Move(index, index - 1);
            Refresh();
        }
    }

    /// <summary>
    /// 把一行下移一位。
    /// </summary>
    /// <param name="row">那一行。</param>
    [RelayCommand]
    private void MoveDown(LineStopRow row)
    {
        int index = Stops.IndexOf(row);
        if (index >= 0 && index < Stops.Count - 1)
        {
            Stops.Move(index, index + 1);
            Refresh();
        }
    }

    /// <summary>
    /// 从线路里去掉一站。
    /// </summary>
    /// <param name="row">那一行。</param>
    [RelayCommand]
    private void Remove(LineStopRow row)
    {
        if (SelectedStop == row)
        {
            SelectedStop = null;
        }

        Stops.Remove(row);
        Refresh();
    }

    /// <summary>
    /// 保存：检查名称、时间和站点，写进数据库。
    /// </summary>
    [RelayCommand]
    private void Save()
    {
        string name = Name.Trim();
        string? problem = name.Length == 0 ? "线路名不能为空。"
            : !IsValidTime(FirstBus) || !IsValidTime(LastBus) ? "首末班时间请按 06:00 这样填。"
            : Stops.Count < 2 ? "线路至少要有两个站。"
            : Stops.Take(Stops.Count - 1).Any(row => row.Minutes <= 0) ? "站间时间必须大于 0。"
            : null;
        Line? sameName = _service.Database.FindLineByName(name);
        if (problem == null && sameName != null && sameName.Id != _original?.Id)
        {
            problem = "已经有叫“" + name + "”的线路了。";
        }

        if (problem != null)
        {
            Message = problem;
            return;
        }

        Line line = Preview!;
        TransitMode mode = IsMetro ? TransitMode.Metro : TransitMode.Bus;
        int id;
        if (_original == null)
        {
            id = _service.Database.AddLine(name, FirstBus.Trim(), LastBus.Trim(), line.StopIds, line.MinutesToNext, null, null, mode, "");
        }
        else
        {
            id = _original.Id;
            _service.Database.UpdateLine(new Line(
                id, name, FirstBus.Trim(), LastBus.Trim(), line.StopIds, line.MinutesToNext, line.Path, line.StopPoints, mode, _original.Color));
        }

        _saved(id);
    }

    /// <summary>
    /// 取消：什么也不改。
    /// </summary>
    [RelayCommand]
    private void Cancel()
    {
        _cancelled();
    }

    /// <summary>
    /// 删除这条线路。第一次点只是要求确认，再点一次才真的删。
    /// </summary>
    [RelayCommand]
    private void Delete()
    {
        if (_original == null)
        {
            return;
        }

        if (!IsConfirmingDelete)
        {
            IsConfirmingDelete = true;
            return;
        }

        _service.Database.DeleteLine(_original.Id);
        _saved(-1);
    }

    /// <summary>
    /// 站点序列变了以后：给每一行重新编号，重新填到下一站的时间（记得的用记得的，不记得的按距离估算），更新小结，通知地图。
    /// </summary>
    private void Refresh()
    {
        for (int i = 0; i < Stops.Count; i++)
        {
            LineStopRow row = Stops[i];
            row.Number = i + 1;
            row.IsLast = i == Stops.Count - 1;
            if (!row.IsLast)
            {
                int next = Stops[i + 1].StopId;
                row.SetMinutesQuietly(_knownMinutes.TryGetValue((row.StopId, next), out int known) ? known : Estimate(row.StopId, next));
            }
        }

        UpdateSummary();
        OnPropertyChanged(nameof(Preview));
        Changed?.Invoke();
    }

    /// <summary>
    /// 更新站数和总时间的小结。
    /// </summary>
    private void UpdateSummary()
    {
        int total = Stops.Take(Math.Max(Stops.Count - 1, 0)).Sum(row => row.Minutes);
        SummaryText = Stops.Count == 0
            ? "还没有站。打开下面的“在地图上点站追加”，在地图上依次点站。"
            : Stops.Count + " 站，全程约 " + total + " 分钟";
    }

    /// <summary>
    /// 按两站之间的直线距离估算行驶分钟数（和导入数据时补时间的规则一样）。
    /// </summary>
    /// <param name="from">出发站。</param>
    /// <param name="to">到达站。</param>
    /// <returns>分钟数，至少 1。</returns>
    private int Estimate(int from, int to)
    {
        Stop? a = Array.Find(_service.Stops, stop => stop.Id == from);
        Stop? b = Array.Find(_service.Stops, stop => stop.Id == to);
        return a == null || b == null ? 1 : Geo.EstimateMinutes(a.Latitude, a.Longitude, b.Latitude, b.Longitude);
    }

    /// <summary>
    /// 时间格式对不对：两位小时、冒号、两位分钟，例如 06:00。
    /// </summary>
    /// <param name="text">时间文字。</param>
    /// <returns>对返回 true。</returns>
    private static bool IsValidTime(string text)
    {
        return Regex.IsMatch(text.Trim(), "^([01][0-9]|2[0-3]):[0-5][0-9]$");
    }

    /// <summary>
    /// 地图预览要跟着名字和交通方式变（颜色按交通方式取）。
    /// </summary>
    /// <param name="value">新值。</param>
    partial void OnIsMetroChanged(bool value)
    {
        OnPropertyChanged(nameof(Preview));
        Changed?.Invoke();
    }
}

/// <summary>
/// 线路编辑区里的一行：第几站、站名、到下一站多少分钟。
/// </summary>
public partial class LineStopRow : ViewModelBase
{
    /// <summary>所属的编辑器：改了分钟数要告诉它。</summary>
    private readonly LineEditorViewModel _editor;

    /// <summary>是否正在由编辑器自动填分钟数（这时不算管理员改的）。</summary>
    private bool _settingQuietly;

    /// <summary>
    /// 创建一行。
    /// </summary>
    /// <param name="editor">所属的编辑器。</param>
    /// <param name="stopId">站点编号。</param>
    /// <param name="name">站名。</param>
    public LineStopRow(LineEditorViewModel editor, int stopId, string name)
    {
        _editor = editor;
        StopId = stopId;
        Name = name;
    }

    /// <summary>所属的编辑器，行里的按钮通过它找到命令。</summary>
    public LineEditorViewModel Editor
    {
        get { return _editor; }
    }

    /// <summary>站点编号。</summary>
    public int StopId { get; }

    /// <summary>站名。</summary>
    public string Name { get; }

    /// <summary>第几站，从 1 开始。</summary>
    [ObservableProperty]
    public partial int Number { get; set; }

    /// <summary>是不是最后一站（最后一站没有“到下一站”的时间）。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNext))]
    public partial bool IsLast { get; set; }

    /// <summary>后面还有站，显示到下一站的时间。</summary>
    public bool HasNext
    {
        get { return !IsLast; }
    }

    /// <summary>到下一站的预估分钟数。</summary>
    [ObservableProperty]
    public partial int Minutes { get; set; }

    /// <summary>
    /// 由编辑器自动填分钟数，不当作管理员改的。
    /// </summary>
    /// <param name="minutes">分钟数。</param>
    internal void SetMinutesQuietly(int minutes)
    {
        _settingQuietly = true;
        Minutes = minutes;
        _settingQuietly = false;
    }

    /// <summary>
    /// 分钟数变了：是管理员在界面上改的，就告诉编辑器记下来。
    /// </summary>
    /// <param name="value">新的分钟数。</param>
    partial void OnMinutesChanged(int value)
    {
        if (!_settingQuietly)
        {
            _editor.OnMinutesEdited(this);
        }
    }
}