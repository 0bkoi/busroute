using System.Text.Json.Serialization;

using Avalonia.Media;

using AvaloniaKit.Settings;

using CommunityToolkit.Mvvm.ComponentModel;

namespace BusRoute.Gui.ViewModels;

/// <summary>
/// 显示设置：只影响“看起来什么样”，不影响查询结果。
/// 右上角的设置面板按属性上的 <see cref="SettingAttribute"/> 自动生成控件、改这里的值，地图控件和各个面板读这里的值，值一变画面就跟着变。
/// 设置会自动存到数据库旁边的 display.json，下次启动时读回来（见 AvaloniaKit 的 JsonSettings）。
/// </summary>
public partial class DisplaySettings : ViewModelBase
{
    // ---------------- 底图

    /// <summary>是否显示底图（街道、水系那一层）。</summary>
    [ObservableProperty]
    [Setting("底图", "显示底图")]
    public partial bool ShowTiles { get; set; } = true;

    /// <summary>底图的亮度，0.2 到 1。1 是原样，越小越暗。</summary>
    [ObservableProperty]
    [Setting("底图", "亮度", Min = 0.2, Max = 1, Format = "0%", EnabledBy = nameof(ShowTiles))]
    public partial double TileBrightness { get; set; } = 1;

    // ---------------- 全部线路

    /// <summary>全部线路（线网）的不透明度，0 到 1。0 是不画。</summary>
    [ObservableProperty]
    [Setting("全部线路", "明显程度", Min = 0, Max = 1, Format = "0%", Tip = "拉到最左就不画")]
    public partial double NetworkOpacity { get; set; } = 1;

    /// <summary>全部线路的线宽，单位像素。</summary>
    [ObservableProperty]
    [Setting("全部线路", "粗细", Min = 0.5, Max = 3, Format = "0.0")]
    public partial double NetworkWidth { get; set; } = 1.2;

    // ---------------- 地铁

    /// <summary>是否画地铁线路（官方颜色，画在公交线网上面）。</summary>
    [ObservableProperty]
    [Setting("地铁", "显示地铁")]
    public partial bool ShowMetro { get; set; } = true;

    /// <summary>地铁线路的线宽，单位像素。</summary>
    [ObservableProperty]
    [Setting("地铁", "线的粗细", Min = 1, Max = 8, Format = "0.0", EnabledBy = nameof(ShowMetro))]
    public partial double MetroWidth { get; set; } = 3.5;

    /// <summary>缩放级别达到多少开始显示地铁站。</summary>
    [ObservableProperty]
    [Setting("地铁", "车站从第几级", Min = 9, Max = 16, Step = 0.5, Format = "0.0", EnabledBy = nameof(ShowMetro))]
    public partial double MetroStopsMinZoom { get; set; } = 11.5;

    /// <summary>缩放级别达到多少开始显示地铁站名。</summary>
    [ObservableProperty]
    [Setting("地铁", "站名从第几级", Min = 10, Max = 17, Step = 0.5, Format = "0.0", EnabledBy = nameof(ShowMetro))]
    public partial double MetroNamesMinZoom { get; set; } = 13;

    // ---------------- 站点

    /// <summary>放大后是否显示站点的圆点。</summary>
    [ObservableProperty]
    [Setting("站点", "显示圆点")]
    public partial bool ShowStops { get; set; } = true;

    /// <summary>缩放级别达到多少开始显示站点圆点。</summary>
    [ObservableProperty]
    [Setting("站点", "从第几级显示", Min = 11, Max = 17, Step = 0.5, Format = "0.0", EnabledBy = nameof(ShowStops), Tip = "缩放级别：数字越小，越早（看得越远时）就显示")]
    public partial double StopsMinZoom { get; set; } = 13.5;

    /// <summary>站点圆点的半径，单位像素。</summary>
    [ObservableProperty]
    [Setting("站点", "圆点大小", Min = 1, Max = 6, Format = "0.0", EnabledBy = nameof(ShowStops))]
    public partial double StopDotSize { get; set; } = 2.5;

    /// <summary>是否显示站名。</summary>
    [ObservableProperty]
    [Setting("站点", "显示站名", EnabledBy = nameof(ShowStops))]
    public partial bool ShowStopNames { get; set; } = true;

    /// <summary>缩放级别达到多少开始显示站名。</summary>
    [ObservableProperty]
    [Setting("站点", "站名从第几级", Min = 12, Max = 18, Step = 0.5, Format = "0.0", EnabledBy = nameof(ShowStopNames))]
    public partial double NamesMinZoom { get; set; } = 15;

    /// <summary>地图上站名的字号。</summary>
    [ObservableProperty]
    [Setting("站点", "站名字号", Min = 9, Max = 16, Step = 1)]
    public partial double LabelSize { get; set; } = 11;

    // ---------------- 突出显示的路线

    /// <summary>突出显示的路线画多粗，单位像素。</summary>
    [ObservableProperty]
    [Setting("路线", "线的粗细", Min = 2, Max = 9, Format = "0.0")]
    public partial double RouteWidth { get; set; } = 4.5;

    /// <summary>路线上途经站的小圆点半径，单位像素。</summary>
    [ObservableProperty]
    [Setting("路线", "途经站圆点", Min = 0, Max = 4, Format = "0.0", Tip = "路线上途经站的小圆点，拉到最左就不画")]
    public partial double RouteStopSize { get; set; } = 1.8;

    /// <summary>上车、换乘、下车站的大圆点半径，单位像素。</summary>
    [ObservableProperty]
    [Setting("路线", "换乘站圆点", Min = 3, Max = 10, Format = "0.0", Tip = "上车、换乘、下车站的大圆点")]
    public partial double KeyStopSize { get; set; } = 6;

    /// <summary>上车、换乘、下车站站名的字号。</summary>
    [ObservableProperty]
    [Setting("路线", "换乘站字号", Min = 10, Max = 18, Step = 1)]
    public partial double KeyLabelSize { get; set; } = 13;

    // ---------------- 搜索过程

    /// <summary>显示路线前，是否先在地图上回放最短路算法的搜索过程（从起点像水一样漫开，漫到终点为止）。</summary>
    [ObservableProperty]
    [Setting("搜索过程", "回放搜索过程", Tip = "显示路线前，先播放算法从起点一站一站往外搜、直到搜到终点的过程")]
    public partial bool ShowSearch { get; set; } = true;

    /// <summary>回放搜索过程用多少秒（再按动画速度缩放）。</summary>
    [ObservableProperty]
    [Setting("搜索过程", "时长", Min = 0.5, Max = 5, Step = 0.5, Format = "0.0", Unit = "秒", EnabledBy = nameof(ShowSearch))]
    public partial double SearchSeconds { get; set; } = 1.5;

    /// <summary>播放完以后，搜到过的站还留多明显，0 是不留。</summary>
    [ObservableProperty]
    [Setting("搜索过程", "播完后保留", Min = 0, Max = 1, Format = "0%", EnabledBy = nameof(ShowSearch), Tip = "路线画出来以后，搜到过的范围还留多明显；拉到最左就不留")]
    public partial double SearchRemain { get; set; } = 0.35;

    // ---------------- 路线动画

    /// <summary>搜索过程放完以后，路线从终点往回画到起点（算法沿“前一个节点”倒推路径的过程），而不是从起点画到终点。</summary>
    [ObservableProperty]
    [Setting("路线动画", "从终点回溯", EnabledBy = nameof(ShowSearch), Tip = "搜到终点后停一下，再沿路线从终点画回起点：算法就是这样倒推出路径的")]
    public partial bool ShowBacktrack { get; set; }

    /// <summary>从终点回溯画完整条路线用多少秒（一倍速时）。</summary>
    [ObservableProperty]
    [Setting("路线动画", "回溯时长", Min = 1, Max = 5, Step = 0.5, Format = "0.0", Unit = "秒", EnabledBy = nameof(ShowBacktrack))]
    public partial double BacktrackSeconds { get; set; } = 2.5;

    /// <summary>起点、换乘站、终点的标记是不是等线画到那里才出现。关着时一直显示。</summary>
    [ObservableProperty]
    [Setting("路线动画", "站点标记随线出现", Tip = "关着时起点、换乘站、终点一直显示；打开后线画到哪一站，那一站才出现并闪一下")]
    public partial bool MarkersFollowLine { get; set; }

    /// <summary>画线时左边的时间轴跟着标亮正在画的那一段乘车。</summary>
    [ObservableProperty]
    [Setting("路线动画", "时间轴跟着标亮", Tip = "线画到哪一段，左边时间轴上那一段就亮起来")]
    public partial bool TimelineFollow { get; set; }

    // ---------------- 面板

    /// <summary>面板的默认底色。</summary>
    private const string DefaultPanelTint = "#182133";

    /// <summary>面板底色，例如 #182133。不透明度由 <see cref="PanelOpacity"/> 单独设置。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PanelTintBrush))]
    [Setting("面板", "底色", Tip = "输入 #RRGGBB 颜色，例如 #182133；离开输入框后生效")]
    public partial string PanelTint { get; set; } = DefaultPanelTint;

    /// <summary>面板底色的画刷。遇到无效的颜色时用默认底色。</summary>
    [JsonIgnore]
    public IBrush PanelTintBrush
    {
        get
        {
            Color color = PanelTint != null && Color.TryParse(PanelTint, out Color parsed) ? parsed : Color.Parse(DefaultPanelTint);
            return new SolidColorBrush(Color.FromRgb(color.R, color.G, color.B));
        }
    }

    /// <summary>面板底色的不透明度，0 到 1。越小越透，越大字越清楚。</summary>
    [ObservableProperty]
    [Setting("面板", "底色不透明度", Min = 0.1, Max = 1, Format = "0%", Tip = "越往左越透，越往右字越清楚")]
    public partial double PanelOpacity { get; set; } = 0.1;

    /// <summary>面板后面的毛玻璃有多模糊，0 是不模糊。</summary>
    [ObservableProperty]
    [Setting("面板", "模糊程度", Min = 0, Max = 40, Format = "0")]
    public partial double GlassBlur { get; set; } = 3;

    /// <summary>毛玻璃透过来的颜色加浓多少倍，1 是不变。</summary>
    [ObservableProperty]
    [Setting("面板", "色彩保留", Min = 0.5, Max = 2.5, Format = "0.0", Tip = "1.0 保留原有颜色；低于 1 降低饱和度，高于 1 提高饱和度")]
    public partial double GlassSaturation { get; set; } = 1.0;

    // ---------------- 性能

    /// <summary>是否显示帧率和耗时：左上角是框架自带的帧率和耗时曲线，地图左下角是地图各部分的准备耗时。</summary>
    [ObservableProperty]
    [Setting("性能", "显示帧率和耗时", Tip = "左上角：每秒帧数、每帧渲染和布局的耗时曲线（框架自带）。地图下方：地图每一部分在界面线程上花了多少毫秒")]
    public partial bool ShowDiagnostics { get; set; }

    // ---------------- 动画

    /// <summary>是否播放动画（视野飞过去、路线从起点画到终点）。关掉后一步到位。</summary>
    [ObservableProperty]
    [Setting("动画", "播放动画", Tip = "视野飞过去、路线从起点画到终点")]
    public partial bool Animate { get; set; } = true;

    /// <summary>动画速度的倍数：2 是两倍速。</summary>
    [ObservableProperty]
    [Setting("动画", "速度", Min = 0.5, Max = 2.5, Format = "0.0×", EnabledBy = nameof(Animate))]
    public partial double AnimationSpeed { get; set; } = 1;
}