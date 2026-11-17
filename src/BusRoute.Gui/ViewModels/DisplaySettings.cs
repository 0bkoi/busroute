using System.Reflection;

using CommunityToolkit.Mvvm.ComponentModel;

namespace BusRoute.Gui.ViewModels;

/// <summary>
/// 显示设置：只影响“看起来什么样”，不影响查询结果。
/// 右上角的设置面板改这里的值，地图控件和各个面板读这里的值，值一变画面就跟着变。
/// 设置会自动存到数据库旁边的 display.json，下次启动时读回来（见 AvaloniaKit 的 JsonSettings）。
/// </summary>
public partial class DisplaySettings : ViewModelBase
{
    // ---------------- 底图

    /// <summary>是否显示底图（街道、水系那一层）。</summary>
    [ObservableProperty]
    public partial bool ShowTiles { get; set; } = true;

    /// <summary>底图的亮度，0.2 到 1。1 是原样，越小越暗。</summary>
    [ObservableProperty]
    public partial double TileBrightness { get; set; } = 1;

    // ---------------- 全部线路

    /// <summary>全部线路（线网）的不透明度，0 到 1。0 是不画。</summary>
    [ObservableProperty]
    public partial double NetworkOpacity { get; set; } = 1;

    /// <summary>全部线路的线宽，单位像素。</summary>
    [ObservableProperty]
    public partial double NetworkWidth { get; set; } = 1.2;

    // ---------------- 站点

    /// <summary>放大后是否显示站点的圆点。</summary>
    [ObservableProperty]
    public partial bool ShowStops { get; set; } = true;

    /// <summary>缩放级别达到多少开始显示站点圆点。</summary>
    [ObservableProperty]
    public partial double StopsMinZoom { get; set; } = 13.5;

    /// <summary>站点圆点的半径，单位像素。</summary>
    [ObservableProperty]
    public partial double StopDotSize { get; set; } = 2.5;

    /// <summary>是否显示站名。</summary>
    [ObservableProperty]
    public partial bool ShowStopNames { get; set; } = true;

    /// <summary>缩放级别达到多少开始显示站名。</summary>
    [ObservableProperty]
    public partial double NamesMinZoom { get; set; } = 15;

    /// <summary>地图上站名的字号。</summary>
    [ObservableProperty]
    public partial double LabelSize { get; set; } = 11;

    // ---------------- 突出显示的路线

    /// <summary>突出显示的路线画多粗，单位像素。</summary>
    [ObservableProperty]
    public partial double RouteWidth { get; set; } = 4.5;

    /// <summary>路线上途经站的小圆点半径，单位像素。</summary>
    [ObservableProperty]
    public partial double RouteStopSize { get; set; } = 1.8;

    /// <summary>上车、换乘、下车站的大圆点半径，单位像素。</summary>
    [ObservableProperty]
    public partial double KeyStopSize { get; set; } = 6;

    /// <summary>上车、换乘、下车站站名的字号。</summary>
    [ObservableProperty]
    public partial double KeyLabelSize { get; set; } = 13;

    // ---------------- 面板

    /// <summary>面板底色的不透明度，0 到 1。越小越透，越大字越清楚。</summary>
    [ObservableProperty]
    public partial double PanelOpacity { get; set; } = 0.55;

    /// <summary>面板后面的毛玻璃有多模糊，0 是不模糊。</summary>
    [ObservableProperty]
    public partial double GlassBlur { get; set; } = 22;

    /// <summary>毛玻璃透过来的颜色加浓多少倍，1 是不变。</summary>
    [ObservableProperty]
    public partial double GlassSaturation { get; set; } = 1.6;

    // ---------------- 动画

    /// <summary>是否播放动画（视野飞过去、路线从起点画到终点）。关掉后一步到位。</summary>
    [ObservableProperty]
    public partial bool Animate { get; set; } = true;

    /// <summary>动画速度的倍数：2 是两倍速。</summary>
    [ObservableProperty]
    public partial double AnimationSpeed { get; set; } = 1;

    /// <summary>
    /// 全部恢复成默认值：新建一个默认的设置对象，把它的每个属性值抄过来。
    /// </summary>
    public void Reset()
    {
        DisplaySettings defaults = new DisplaySettings();
        foreach (PropertyInfo property in typeof(DisplaySettings).GetProperties())
        {
            if (property.CanWrite)
            {
                property.SetValue(this, property.GetValue(defaults));
            }
        }
    }
}