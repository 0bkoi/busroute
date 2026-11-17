using System;
using System.Globalization;
using System.Linq;

using BusRoute.Core;
using BusRoute.Core.Model;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BusRoute.Gui.ViewModels;

/// <summary>
/// 新建或修改一个站点（管理员）。“站点”页在编辑时显示它，代替站点详情。
/// <para>
/// 改名字直接在输入框里改；改位置先点“在地图上选位置”，再在地图上点一下。
/// 点“保存”才写进数据库并重新建图，点“取消”什么也不改。
/// </para>
/// </summary>
public partial class StopEditorViewModel : ViewModelBase
{
    /// <summary>公交服务，通过它读写数据库。</summary>
    private readonly TransitService _service;

    /// <summary>保存或删除以后调用：参数是要接着显示的站点编号（删除了是 -1）。</summary>
    private readonly Action<int> _saved;

    /// <summary>点“取消”以后调用。</summary>
    private readonly Action _cancelled;

    /// <summary>
    /// 创建站点编辑器。
    /// </summary>
    /// <param name="service">公交服务。</param>
    /// <param name="stop">要修改的站点；新建时为 null。</param>
    /// <param name="location">新建时的初始位置（比如在地图上右键的地方）；没有时为 null，要先选位置。</param>
    /// <param name="saved">保存或删除以后调用，参数是要接着显示的站点编号（删除了是 -1）。</param>
    /// <param name="cancelled">点“取消”以后调用。</param>
    public StopEditorViewModel(TransitService service, Stop? stop, GeoPoint? location, Action<int> saved, Action cancelled)
    {
        _service = service;
        _saved = saved;
        _cancelled = cancelled;
        StopId = stop?.Id ?? -1;
        Name = stop?.Name ?? "";
        Location = stop != null ? new GeoPoint(stop.Latitude, stop.Longitude) : location;

        // 经过这个站的线路数：有线路经过的站不能删（数据库也会拦），先告诉管理员。
        LineCount = stop == null ? 0 : service.Lines.Count(line => line.StopIds.Contains(stop.Id));
    }

    /// <summary>正在修改的站点编号；新建时是 -1。</summary>
    public int StopId { get; }

    /// <summary>是不是新建。</summary>
    public bool IsNew
    {
        get { return StopId < 0; }
    }

    /// <summary>是不是修改已有的站（只有这时才能删除）。</summary>
    public bool IsExisting
    {
        get { return StopId >= 0; }
    }

    /// <summary>编辑区的标题。</summary>
    public string Title
    {
        get { return IsNew ? "新建站点" : "编辑站点"; }
    }

    /// <summary>经过这个站的线路数（分方向计）。</summary>
    public int LineCount { get; }

    /// <summary>站名。</summary>
    [ObservableProperty]
    public partial string Name { get; set; }

    /// <summary>位置；新建还没选位置时为 null。地图上在这里画一个标记。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LocationText))]
    public partial GeoPoint? Location { get; set; }

    /// <summary>位置写成文字。</summary>
    public string LocationText
    {
        get
        {
            return Location is GeoPoint point
                ? "纬度 " + point.Latitude.ToString("F5", CultureInfo.InvariantCulture) + "，经度 " + point.Longitude.ToString("F5", CultureInfo.InvariantCulture)
                : "还没有选位置";
        }
    }

    /// <summary>是否正在等用户在地图上点新位置。地图在这时把鼠标变成十字，点一下就是选位置，不会跳到别的站。</summary>
    [ObservableProperty]
    public partial bool IsPickingLocation { get; set; }

    /// <summary>提示，比如“站名不能为空”。</summary>
    [ObservableProperty]
    public partial string Message { get; set; } = "";

    /// <summary>删除按钮是否已经点过一次，正在等确认。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DeleteText))]
    public partial bool IsConfirmingDelete { get; set; }

    /// <summary>删除按钮上的字。</summary>
    public string DeleteText
    {
        get { return IsConfirmingDelete ? "确定删除？再点一次" : "删除这个站"; }
    }

    /// <summary>删除按钮下面的说明。</summary>
    public string DeleteNote
    {
        get { return LineCount > 0 ? "有 " + LineCount + " 条线路经过这个站，要先在线路里去掉它才能删除。" : "没有线路经过这个站，可以删除。"; }
    }

    /// <summary>
    /// 在地图上选好了位置（地图在选位置状态下被点了一下）。
    /// </summary>
    /// <param name="latitude">纬度。</param>
    /// <param name="longitude">经度。</param>
    public void PickLocation(double latitude, double longitude)
    {
        Location = new GeoPoint(latitude, longitude);
        IsPickingLocation = false;
    }

    /// <summary>
    /// 保存：检查站名和位置，写进数据库。站名不能和别的站重复。
    /// </summary>
    [RelayCommand]
    private void Save()
    {
        string name = Name.Trim();
        if (name.Length == 0)
        {
            Message = "站名不能为空。";
            return;
        }

        if (Location is not GeoPoint location)
        {
            Message = "请先在地图上选位置。";
            return;
        }

        Stop? sameName = _service.Database.FindStopByName(name);
        if (sameName != null && sameName.Id != StopId)
        {
            Message = "已经有叫“" + name + "”的站了。";
            return;
        }

        int id = StopId;
        if (IsNew)
        {
            id = _service.Database.AddStop(name, location.Latitude, location.Longitude);
        }
        else
        {
            _service.Database.UpdateStop(new Stop(StopId, name, location.Latitude, location.Longitude));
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
    /// 删除这个站。第一次点只是要求确认，再点一次才真的删；有线路经过时不能删。
    /// </summary>
    [RelayCommand]
    private void Delete()
    {
        if (LineCount > 0)
        {
            Message = DeleteNote;
            return;
        }

        if (!IsConfirmingDelete)
        {
            IsConfirmingDelete = true;
            return;
        }

        try
        {
            _service.Database.DeleteStop(StopId);
        }
        catch (InvalidOperationException ex)
        {
            Message = ex.Message;
            return;
        }

        _saved(-1);
    }
}