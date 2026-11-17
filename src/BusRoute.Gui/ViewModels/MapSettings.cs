using CommunityToolkit.Mvvm.ComponentModel;

namespace BusRoute.Gui.ViewModels;

/// <summary>
/// 显示设置：只影响“看起来什么样”，不影响查询结果。
/// 右上角的设置面板改这里的值，地图控件和主窗口读这里的值，值一变画面就跟着变。
/// </summary>
public partial class MapSettings : ViewModelBase
{
    /// <summary>是否显示底图（街道、水系那一层）。</summary>
    [ObservableProperty]
    public partial bool ShowTiles { get; set; } = true;

    /// <summary>底图的亮度，0.2 到 1。1 是原样，越小越暗。</summary>
    [ObservableProperty]
    public partial double TileBrightness { get; set; } = 1;

    /// <summary>全部线路（线网）的不透明度，0 到 1。0 是不画。</summary>
    [ObservableProperty]
    public partial double NetworkOpacity { get; set; } = 1;

    /// <summary>放大后是否显示站点的圆点。</summary>
    [ObservableProperty]
    public partial bool ShowStops { get; set; } = true;

    /// <summary>再放大后是否显示站名。</summary>
    [ObservableProperty]
    public partial bool ShowStopNames { get; set; } = true;

    /// <summary>突出显示的路线画多粗，单位像素。</summary>
    [ObservableProperty]
    public partial double RouteWidth { get; set; } = 4.5;

    /// <summary>面板后面的毛玻璃有多模糊，0 是不模糊。</summary>
    [ObservableProperty]
    public partial double GlassBlur { get; set; } = 22;

    /// <summary>面板底色的不透明度，0 到 1。越小越透，越大字越清楚。</summary>
    [ObservableProperty]
    public partial double PanelOpacity { get; set; } = 0.55;

    /// <summary>是否播放动画（视野飞过去、路线从起点画到终点）。关掉后一步到位。</summary>
    [ObservableProperty]
    public partial bool Animate { get; set; } = true;

    /// <summary>
    /// 全部恢复成默认值。
    /// </summary>
    public void Reset()
    {
        MapSettings defaults = new MapSettings();
        ShowTiles = defaults.ShowTiles;
        TileBrightness = defaults.TileBrightness;
        NetworkOpacity = defaults.NetworkOpacity;
        ShowStops = defaults.ShowStops;
        ShowStopNames = defaults.ShowStopNames;
        RouteWidth = defaults.RouteWidth;
        GlassBlur = defaults.GlassBlur;
        PanelOpacity = defaults.PanelOpacity;
        Animate = defaults.Animate;
    }
}