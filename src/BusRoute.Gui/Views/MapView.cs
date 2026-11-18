using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Rendering;

using AvaloniaKit.Diagnostics;
using AvaloniaKit.Effects;
using AvaloniaKit.Floating;
using AvaloniaKit.Map;

using BusRoute.Core;
using BusRoute.Core.Model;
using BusRoute.Core.Routing;
using BusRoute.Gui.ViewModels;

namespace BusRoute.Gui.Views;

/// <summary>
/// 线网地图：自己画的控件。从下往上依次是底图、全部线路、站点、突出显示的内容（一个乘车方案、一条线路或一个站点）、面板后面的毛玻璃。
/// 支持滚轮缩放、按住拖动、左键点站点、右键菜单；视野自动移动时有一段“飞过去”的动画。
/// <para>
/// 和公交无关的通用部分都在 AvaloniaKit 项目里：
/// 视野的换算和飞行动画（<see cref="MapCamera"/>）、底图（<see cref="TileLayer"/>）、
/// 大量折线的缓存绘制（<see cref="PolylineLayer"/>）、毛玻璃（<see cref="BackdropBlur"/>）。
/// 这个类只负责把公交数据交给它们，以及画突出显示的内容。
/// </para>
/// <para>
/// 坐标换算分两步：经纬度 → 世界坐标（<see cref="Project"/>，固定不变），
/// 世界坐标 → 屏幕像素（由 <see cref="_camera"/> 负责，缩放和拖动改的就是它）。
/// </para>
/// </summary>
public class MapView : Control
{
    /// <summary>公交服务，从它取所有线路和站点。由界面绑定传进来。</summary>
    public static readonly StyledProperty<TransitService?> ServiceProperty =
        AvaloniaProperty.Register<MapView, TransitService?>(nameof(Service));

    /// <summary>要突出显示的方案；没有时为 null。</summary>
    public static readonly StyledProperty<PlanViewModel?> PlanProperty =
        AvaloniaProperty.Register<MapView, PlanViewModel?>(nameof(Plan));

    /// <summary>要突出显示的一条线路（“线路”页选中的）；没有时为 null。</summary>
    public static readonly StyledProperty<Line?> FocusLineProperty =
        AvaloniaProperty.Register<MapView, Line?>(nameof(FocusLine));

    /// <summary>要突出显示的一个站点及经过它的线路（“站点”页选中的）；没有时为 null。</summary>
    public static readonly StyledProperty<StopViewModel?> FocusStopProperty =
        AvaloniaProperty.Register<MapView, StopViewModel?>(nameof(FocusStop));

    /// <summary>“站点”页里鼠标正指着的线路，地图上把它突出、其他的变淡；没有时为 null。</summary>
    public static readonly StyledProperty<Line?> HoveredLineProperty =
        AvaloniaProperty.Register<MapView, Line?>(nameof(HoveredLine));

    /// <summary>左边查询面板占的区域。地图在它后面画毛玻璃，对准路线时避开它。</summary>
    public static readonly StyledProperty<Rect> PanelAreaProperty =
        AvaloniaProperty.Register<MapView, Rect>(nameof(PanelArea));

    /// <summary>
    /// 浮在地图上的其他玻璃面板（右上角的按钮条、可以拖动的小窗口）各占的区域。
    /// 地图在它们后面画毛玻璃，对准路线时也避开它们。
    /// </summary>
    public static readonly StyledProperty<IReadOnlyList<Rect>> GlassAreasProperty =
        AvaloniaProperty.Register<MapView, IReadOnlyList<Rect>>(nameof(GlassAreas), Array.Empty<Rect>());

    /// <summary>是否在等用户在地图上点一个位置（比如给站点选位置）：这时鼠标是十字，点一下发出 <see cref="LocationPicked"/>。</summary>
    public static readonly StyledProperty<bool> IsPickingLocationProperty =
        AvaloniaProperty.Register<MapView, bool>(nameof(IsPickingLocation));

    /// <summary>地图上要标出的一个位置（比如正在编辑的站点的位置）；没有时为 null。</summary>
    public static readonly StyledProperty<GeoPoint?> MarkerLocationProperty =
        AvaloniaProperty.Register<MapView, GeoPoint?>(nameof(MarkerLocation));

    /// <summary>线路和站点数据的版本：变了说明数据改过（导入、清空、编辑），要重新画全部线路。</summary>
    public static readonly StyledProperty<int> DataVersionProperty =
        AvaloniaProperty.Register<MapView, int>(nameof(DataVersion));

    /// <summary>显示设置。由界面绑定传进来，里面的值一变地图就重画。</summary>
    public static readonly StyledProperty<DisplaySettings> SettingsProperty =
        AvaloniaProperty.Register<MapView, DisplaySettings>(nameof(Settings), new DisplaySettings());

    /// <summary>面板的圆角半径，毛玻璃的形状要和它一致。</summary>
    private const float PanelCornerRadius = 16;

    /// <summary>刚打开时的缩放级别，11.5 级正好看到南京主城。</summary>
    private const double InitialZoom = 11.5;

    /// <summary>最小的缩放级别。</summary>
    private const double MinZoom = 8;

    /// <summary>最大的缩放级别。</summary>
    private const double MaxZoom = 18;

    /// <summary>自动对准路线时最多放大到这一级，免得很短的路线被放得过大。</summary>
    private const double MaxFitZoom = 16;

    /// <summary>对准一个站点时至少放大到这一级。</summary>
    private const double StopFocusZoom = 15.5;

    /// <summary>路线从起点“画”到终点的动画时长，单位秒（一倍速时）。</summary>
    private const double RevealSeconds = 0.8;

    /// <summary>回溯之前停多久（秒，一倍速时）：终点亮起，让人看清搜过的范围。</summary>
    private const double BacktrackPauseSeconds = 0.6;

    /// <summary>站点标记出现时那一圈光环放多久（秒）。</summary>
    private const double PulseSeconds = 0.7;

    /// <summary>鼠标离站点圆点多少像素以内算点中了它。</summary>
    private const double HitRadius = 10;

    /// <summary>换乘的两个站台相距超过这么多米，地图上就画一段步行虚线。</summary>
    private const double WalkDrawMeters = 30;

    /// <summary>下载瓦片时报给服务器的程序标识。</summary>
    private const string UserAgent = "BusRouteCoursework/1.0";

    /// <summary>世界坐标的原点：南京市中心。坐标取相对于它的差值，数值小，画图时精度高。</summary>
    private static readonly Point Origin = WebMercator.Project(32.06, 118.78);

    /// <summary>用哪种底图：有 CARTO 密钥就用 CARTO 的深色底图，否则用 OpenStreetMap 的（程序里调成深色）。</summary>
    private static readonly TileSource Basemap = ChooseBasemap();

    /// <summary>起点标记的颜色，和输入卡里起点前面的圆点一样。</summary>
    private static readonly Color OriginColor = Color.Parse("#4FC3F7");

    /// <summary>终点标记的颜色，和输入卡里终点前面的圆点一样。</summary>
    private static readonly Color DestinationColor = Color.Parse("#FF8A65");

    /// <summary>搜索范围里每个站周围那块圆的半径（米）：连起来就是“被水淹过”的区域。</summary>
    private const double SearchAreaMeters = 300;

    /// <summary>搜索过程里“波前”（最新搜到的一批站）的颜色：亮黄色，和白色的地铁站区分开。</summary>
    private static readonly IBrush FrontBrush = new SolidColorBrush(Color.Parse("#FFE082"));

    private static readonly IBrush BackgroundBrush = new SolidColorBrush(Color.Parse("#0B1020"));
    private static readonly Color NetworkColor = Color.Parse("#B34C6FB5");
    private static readonly Color DimNetworkColor = Color.Parse("#593A5488");
    private static readonly IBrush StopBrush = new SolidColorBrush(Color.Parse("#8FA6DD"));
    private static readonly IBrush LabelBrush = new SolidColorBrush(Color.Parse("#C5CEE0"));
    private static readonly IBrush LabelBackBrush = new SolidColorBrush(Color.Parse("#CC0B1020"));
    private static readonly IBrush OutlineBrush = new SolidColorBrush(Color.Parse("#0B1020"));
    private static readonly Typeface LabelTypeface = new Typeface(FontFamily.Default);
    private static readonly Cursor HandCursor = new Cursor(StandardCursorType.Hand);

    /// <summary>选位置时的鼠标样子：十字。</summary>
    private static readonly Cursor PickCursor = new Cursor(StandardCursorType.Cross);

    /// <summary>标记位置（<see cref="MarkerLocation"/>）的颜色。</summary>
    private static readonly Color MarkerColor = Color.Parse("#FFD54F");

    /// <summary>视野：比例、偏移和飞行动画。</summary>
    private readonly MapCamera _camera = new MapCamera();

    /// <summary>底图。</summary>
    private readonly TileLayer _tiles;

    /// <summary>全部线路。点很多，由图层画成缓存图。</summary>
    private readonly PolylineLayer _network;


    /// <summary>每个有位置的站点的世界坐标，按站点编号查。</summary>
    private Dictionary<int, Point> _stopPositions = new Dictionary<int, Point>();


    /// <summary>地铁站（有地铁线路经过的站点编号）。地图上画成白色圆环。</summary>
    private HashSet<int> _metroStops = new HashSet<int>();

    /// <summary>
    /// 要突出显示的几条折线（世界坐标）：方案的每一段乘车、选中的线路，或者经过选中站点的各条线路。
    /// 突出显示的内容一换就重新算。
    /// </summary>
    private List<List<Point>> _shapes = new List<List<Point>>();

    /// <summary>和 <see cref="_shapes"/> 一一对应：每条折线的颜色。</summary>
    private List<Color> _shapeColors = new List<Color>();

    /// <summary>和 <see cref="_shapes"/> 一一对应：每条折线是哪条线路（站点页用来找鼠标指着的那条）。</summary>
    private List<Line?> _shapeLines = new List<Line?>();

    /// <summary>所有折线加起来的长度（世界坐标），“画线”动画按它算画到了哪里。</summary>
    private double _shapesLength;

    /// <summary>
    /// 突出显示的内容里能点的站：站点编号和它画在哪里（世界坐标）。这些站在任何缩放级别下都可以点。
    /// 同一个站在不同线路上可能画在不同的站台，所以按位置记，而不是只记编号。
    /// </summary>
    private List<(int StopId, Point World)> _clickPoints = new List<(int StopId, Point World)>();

    /// <summary>方案里每一段乘车的上车站在线路里是第几站；找不到时是 -1。和方案的各段一一对应。</summary>
    private List<int> _boardIndexes = new List<int>();

    /// <summary>方案里要走路的几段：从哪走到哪（世界坐标）。地图上画成白色虚线。</summary>
    private List<(Point From, Point To, int BeforeSegment)> _walks = new List<(Point From, Point To, int BeforeSegment)>();

    /// <summary>方案按出行顺序排好的各段（步行和乘车都有），回溯和“标记随线出现”都按它算距离。</summary>
    private readonly List<RoutePart> _routeParts = new List<RoutePart>();

    /// <summary>方案沿出行顺序的全长（世界坐标，含步行）。</summary>
    private double _routeLength;

    /// <summary>
    /// 每段乘车的上车站、下车站离起点多远：Ride 开头的只算乘车线（正着画线时用），Travel 开头的连步行也算（回溯时用）。
    /// 和方案的各段一一对应。
    /// </summary>
    private readonly List<(double RideBoard, double RideAlight, double TravelBoard, double TravelAlight)> _segmentReach =
        new List<(double RideBoard, double RideAlight, double TravelBoard, double TravelAlight)>();

    /// <summary>这一次是否从终点往回画（开了“从终点回溯”，并且放了搜索过程）。</summary>
    private bool _backtracking;

    /// <summary>每个站点标记第一次被画到的时刻（秒），用来画那一下光环。键见 <see cref="MarkerKey"/>。</summary>
    private readonly Dictionary<int, double> _markerShownAt = new Dictionary<int, double>();

    /// <summary>在这个时刻（秒）之前还有光环在放，要接着刷新。</summary>
    private double _pulseUntil;

    /// <summary>左侧时间轴上正在标亮的乘车段。</summary>
    private SegmentViewModel? _timelineSegment;

    /// <summary>方案里的一段：步行或乘车。</summary>
    /// <param name="Points">折线点（世界坐标，按出行方向）。</param>
    /// <param name="Distance">整段长度（世界坐标）。</param>
    /// <param name="RideIndex">第几段乘车；步行段是 -1。</param>
    private sealed record RoutePart(IReadOnlyList<Point> Points, double Distance, int RideIndex);

    /// <summary>是否已经设置过初始视野。要等控件有了大小才能设置。</summary>
    private bool _viewReady;

    /// <summary>“画线”动画是否在等视野移动结束。视野到位后才开始画线。</summary>
    private bool _revealPending;

    /// <summary>“画线”动画开始的时刻（秒）。初始值是很久以前，表示动画早就结束了。</summary>
    private double _revealStart = -1000;

    /// <summary>地图各部分的名字，和 <see cref="_timings"/> 一一对应。</summary>
    private static readonly string[] TimingNames = { "底图", "线网", "站点", "搜索", "路线" };

    /// <summary>地图各部分每帧在界面线程上花的毫秒数（取最近若干帧的平滑值），显示帧率和耗时时用。</summary>
    private readonly double[] _timings = new double[TimingNames.Length];

    /// <summary>播完以后的搜索范围：画好一次存成图，拖动地图时只贴图。</summary>
    private readonly VectorLayer _searchLayer;

    /// <summary><see cref="_searchLayer"/> 现在画的是哪个方案的搜索范围。</summary>
    private PlanViewModel? _searchLayerPlan;

    /// <summary><see cref="_searchLayer"/> 现在用的圆点直径。</summary>
    private double _searchLayerDotSize;

    /// <summary>“搜索过程”动画开始的时刻（秒）。它放完了才开始画线。</summary>
    private double _searchStart = -1000;

    /// <summary>在这个时刻（秒）之前，每一帧都整个重画（见 <see cref="KeepFresh"/>）。</summary>
    private double _freshUntil;

    /// <summary>是否已经向框架申请了下一帧，避免重复申请。</summary>
    private bool _frameRequested;

    /// <summary>正在拖动时，按下鼠标的位置；没在拖动时为 null。</summary>
    private Point? _dragStart;

    /// <summary>开始拖动那一刻的偏移。</summary>
    private Point _offsetAtDragStart;

    static MapView()
    {
        // 这几个属性一变，框架就自动重新调用 Render。
        AffectsRender<MapView>(
            ServiceProperty,
            PlanProperty,
            FocusLineProperty,
            FocusStopProperty,
            HoveredLineProperty,
            PanelAreaProperty,
            GlassAreasProperty,
            MarkerLocationProperty,
            SettingsProperty);
    }

    /// <summary>
    /// 创建地图控件。
    /// </summary>
    public MapView()
    {
        // 画到控件范围外面的部分裁掉。
        ClipToBounds = true;

        _camera.MinScale = WebMercator.ScaleOfZoom(MinZoom);
        _camera.MaxScale = WebMercator.ScaleOfZoom(MaxZoom);

        // 瓦片默认存在程序旁边的 tiles 目录，拷贝程序时可以一起带走；设置了环境变量 BUSROUTE_TILES 时改用它指定的目录。
        // 底图的瓦片和全部线路的缓存图都是在后台准备的，准备好一份就重画一次。
        string tileCache = Environment.GetEnvironmentVariable("BUSROUTE_TILES")
            ?? Path.Combine(AppContext.BaseDirectory, "tiles");
        _tiles = new TileLayer(Basemap, tileCache, UserAgent, InvalidateVisual);
        _network = new PolylineLayer(InvalidateVisual);
        _searchLayer = new VectorLayer(InvalidateVisual);
        Settings.PropertyChanged += OnSettingsChanged;
    }

    /// <summary>界面上要标注的底图来源。</summary>
    public static string Attribution
    {
        get { return Basemap.Attribution; }
    }

    /// <summary>公交服务。</summary>
    public TransitService? Service
    {
        get { return GetValue(ServiceProperty); }
        set { SetValue(ServiceProperty, value); }
    }

    /// <summary>要突出显示的方案。</summary>
    public PlanViewModel? Plan
    {
        get { return GetValue(PlanProperty); }
        set { SetValue(PlanProperty, value); }
    }

    /// <summary>要突出显示的一条线路。</summary>
    public Line? FocusLine
    {
        get { return GetValue(FocusLineProperty); }
        set { SetValue(FocusLineProperty, value); }
    }

    /// <summary>要突出显示的一个站点。</summary>
    public StopViewModel? FocusStop
    {
        get { return GetValue(FocusStopProperty); }
        set { SetValue(FocusStopProperty, value); }
    }

    /// <summary>鼠标正指着的线路。</summary>
    public Line? HoveredLine
    {
        get { return GetValue(HoveredLineProperty); }
        set { SetValue(HoveredLineProperty, value); }
    }

    /// <summary>左边查询面板占的区域。</summary>
    public Rect PanelArea
    {
        get { return GetValue(PanelAreaProperty); }
        set { SetValue(PanelAreaProperty, value); }
    }

    /// <summary>是否在等用户在地图上点一个位置。</summary>
    public bool IsPickingLocation
    {
        get { return GetValue(IsPickingLocationProperty); }
        set { SetValue(IsPickingLocationProperty, value); }
    }

    /// <summary>地图上要标出的一个位置；没有时为 null。</summary>
    public GeoPoint? MarkerLocation
    {
        get { return GetValue(MarkerLocationProperty); }
        set { SetValue(MarkerLocationProperty, value); }
    }

    /// <summary>线路和站点数据的版本。</summary>
    public int DataVersion
    {
        get { return GetValue(DataVersionProperty); }
        set { SetValue(DataVersionProperty, value); }
    }

    /// <summary>浮在地图上的其他玻璃面板各占的区域。</summary>
    public IReadOnlyList<Rect> GlassAreas
    {
        get { return GetValue(GlassAreasProperty); }
        set { SetValue(GlassAreasProperty, value); }
    }

    /// <summary>显示设置。</summary>
    public DisplaySettings Settings
    {
        get { return GetValue(SettingsProperty); }
        set { SetValue(SettingsProperty, value); }
    }

    /// <summary>用户在地图上左键点了一个站点时触发，参数是站点编号。选位置时不触发。</summary>
    public event Action<int>? StopClicked;

    /// <summary>选位置时（<see cref="IsPickingLocation"/>）用户在地图上点了一下，参数是纬度和经度（GCJ-02，和数据一致）。</summary>
    public event Action<double, double>? LocationPicked;

    /// <summary>
    /// 用户在地图上点了右键时触发。参数依次是：点中的站点编号（没点中站点时是 -1），
    /// 以及鼠标位置的纬度和经度（GCJ-02，和数据一致）。
    /// </summary>
    public event Action<int, double, double>? MapMenuRequested;

    /// <summary>当前的缩放级别。</summary>
    private double Zoom
    {
        get { return WebMercator.ZoomOfScale(_camera.Scale); }
    }

    // ------------------------------------------------------------ 坐标换算

    /// <summary>
    /// 经纬度 → 世界坐标。
    /// 数据来自高德，是 GCJ-02 坐标，先转成底图用的 WGS-84，再做墨卡托投影，最后减去原点。
    /// </summary>
    /// <param name="latitude">纬度（GCJ-02）。</param>
    /// <param name="longitude">经度（GCJ-02）。</param>
    /// <returns>世界坐标。</returns>
    private static Point Project(double latitude, double longitude)
    {
        GeoPoint wgs = CoordinateConverter.GcjToWgs(new GeoPoint(latitude, longitude));
        return WebMercator.Project(wgs.Latitude, wgs.Longitude) - Origin;
    }

    /// <summary>
    /// 世界坐标 → 经纬度，是 <see cref="Project"/> 的反运算。右键菜单要知道鼠标点的是哪里时用。
    /// </summary>
    /// <param name="world">世界坐标。</param>
    /// <returns>经纬度（GCJ-02）。</returns>
    private static GeoPoint Unproject(Point world)
    {
        (double latitude, double longitude) = WebMercator.Unproject(world + Origin);
        return CoordinateConverter.WgsToGcj(new GeoPoint(latitude, longitude));
    }

    /// <summary>
    /// 世界坐标 → 屏幕像素。
    /// </summary>
    /// <param name="world">世界坐标。</param>
    /// <returns>屏幕上的位置。</returns>
    private Point ToScreen(Point world)
    {
        return _camera.ToScreen(world);
    }

    /// <summary>
    /// 世界坐标里的一段长度换算成米。整个世界的宽度是赤道的周长，南京附近还要乘纬度的余弦。
    /// </summary>
    /// <param name="length">世界坐标里的长度。</param>
    /// <returns>米数。</returns>
    private static double ToMeters(double length)
    {
        return length * 40075016.686 * Math.Cos(32.06 * Math.PI / 180);
    }

    /// <summary>
    /// 一条线路第 index 站画在哪里（世界坐标）：有这条线路自己的站台位置就用它，否则用站点的位置。
    /// </summary>
    /// <param name="line">线路。</param>
    /// <param name="index">第几站。</param>
    /// <param name="world">位置。</param>
    /// <returns>有位置返回 true；站点没有位置（手动录入的）返回 false。</returns>
    private bool TryGetPlatform(Line line, int index, out Point world)
    {
        if (line.StopPoints.Length == line.StopIds.Length)
        {
            GeoPoint point = line.StopPoints[index];
            world = Project(point.Latitude, point.Longitude);
            return true;
        }

        return _stopPositions.TryGetValue(line.StopIds[index], out world);
    }

    /// <summary>
    /// 两个点之间的直线距离。
    /// </summary>
    /// <param name="a">一个点。</param>
    /// <param name="b">另一个点。</param>
    /// <returns>距离，单位和坐标相同。</returns>
    private static double Distance(Point a, Point b)
    {
        double dx = a.X - b.X;
        double dy = a.Y - b.Y;
        return Math.Sqrt(dx * dx + dy * dy);
    }

    // ------------------------------------------------------------ 数据和突出显示的内容

    /// <summary>
    /// 属性变化时由框架调用：数据换了就重建线网；要突出显示的内容换了就重新算它的形状，并把视野移过去。
    /// </summary>
    /// <param name="change">哪个属性变了。</param>
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == IsPickingLocationProperty)
        {
            Cursor = IsPickingLocation ? PickCursor : null;
        }
        else if (change.Property == ServiceProperty || change.Property == DataVersionProperty)
        {
            BuildNetwork();
            RebuildHighlight();
        }
        else if (change.Property == SettingsProperty)
        {
            // 设置里任何一个值变了都重画。先取消对旧设置的订阅，再订阅新的。
            if (change.OldValue is DisplaySettings oldSettings)
            {
                oldSettings.PropertyChanged -= OnSettingsChanged;
            }

            Settings.PropertyChanged += OnSettingsChanged;
        }
        else if (change.Property == FocusLineProperty
            && change.OldValue is Line oldLine && change.NewValue is Line newLine && oldLine.Id == newLine.Id)
        {
            // 还是同一条线路（编号相同），只是内容变了：正在编辑它。重画，但视野不动、也不重放画线动画，免得每点一个站地图就跳一下。
            RebuildHighlight(false);
        }
        else if (change.Property == PlanProperty
            || change.Property == FocusLineProperty
            || change.Property == FocusStopProperty)
        {
            RebuildHighlight();
        }
    }

    /// <summary>
    /// 显示设置里的某个值变了：重画。
    /// </summary>
    /// <param name="sender">设置对象。</param>
    /// <param name="e">哪个值变了。</param>
    private void OnSettingsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!Settings.ShowBacktrack || !Settings.ShowSearch || !Settings.Animate)
        {
            _backtracking = false;
        }

        if (!Settings.TimelineFollow)
        {
            SetTimelineSegment(null);
        }

        ApplyDiagnostics();
        InvalidateVisual();
    }

    /// <summary>
    /// 控件放进窗口时：按设置打开或关闭框架自带的帧率显示（要有窗口才能设置）。
    /// </summary>
    /// <param name="e">事件参数。</param>
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        ApplyDiagnostics();
    }

    /// <summary>
    /// 按“显示帧率和耗时”打开或关闭框架自带的诊断显示：每秒帧数，以及每帧渲染、布局的耗时曲线。
    /// </summary>
    private void ApplyDiagnostics()
    {
        TopLevel? window = TopLevel.GetTopLevel(this);
        if (window != null)
        {
            window.RendererDiagnostics.DebugOverlays = Settings.ShowDiagnostics
                ? RendererDebugOverlays.Fps | RendererDebugOverlays.RenderTimeGraph | RendererDebugOverlays.LayoutTimeGraph
                : RendererDebugOverlays.None;
        }
    }

    /// <summary>
    /// 记下地图某一部分这一帧花的时间：从 start 到现在，平滑后存进 <see cref="_timings"/>，然后把 start 挪到现在。
    /// </summary>
    /// <param name="part">第几部分，见 <see cref="TimingNames"/>。</param>
    /// <param name="start">这一部分开始的时刻（<see cref="Stopwatch.GetTimestamp"/>），记完后改成现在。</param>
    private void Measure(int part, ref long start)
    {
        long now = Stopwatch.GetTimestamp();
        double milliseconds = Stopwatch.GetElapsedTime(start, now).TotalMilliseconds;
        _timings[part] = (_timings[part] * 0.9) + (milliseconds * 0.1);
        start = now;
    }

    /// <summary>
    /// 在地图左下角（查询面板右边）写出各部分的耗时。
    /// 这里量的是界面线程准备画面的时间；真正把像素画出来是在渲染线程，看左上角框架自带的曲线。
    /// </summary>
    /// <param name="context">画图工具。</param>
    private void DrawTimings(DrawingContext context)
    {
        double total = 0;
        List<string> parts = new List<string>();
        for (int i = 0; i < _timings.Length; i++)
        {
            total += _timings[i];
            parts.Add(TimingNames[i] + " " + _timings[i].ToString("0.0", CultureInfo.InvariantCulture));
        }

        string text = "渲染：" + RenderBackendProbe.Description + " · 地图准备 " + total.ToString("0.0", CultureInfo.InvariantCulture) + " ms：" + string.Join(" · ", parts);
        FormattedText formatted = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, LabelTypeface, 12, Brushes.White);
        Point origin = new Point(PanelArea.Right + 12, Bounds.Height - formatted.Height - 10);
        context.FillRectangle(LabelBackBrush, new Rect(origin, new Size(formatted.Width, formatted.Height)).Inflate(4));
        context.DrawText(formatted, origin);
    }

    /// <summary>
    /// 算出每个站点的世界坐标，并把所有线路的形状交给线网图层。
    /// </summary>
    private void BuildNetwork()
    {
        _stopPositions = new Dictionary<int, Point>();
        if (Service == null)
        {
            _network.SetLines(new List<List<Point>>());
            return;
        }

        foreach (Stop stop in Service.Stops)
        {
            // 手动录入的站点经纬度是 0，没有位置，画不出来，不放进字典。
            if (stop.Latitude != 0 || stop.Longitude != 0)
            {
                _stopPositions[stop.Id] = Project(stop.Latitude, stop.Longitude);
            }
        }

        // 公交进线网缓存；地铁单独记下，按官方颜色画。
        // 公交是普通线（颜色由图层统一定）；地铁带官方颜色，是强调线，画得更粗、在公交上面。
        List<(IReadOnlyList<Point> Points, Color? Color)> lines = new List<(IReadOnlyList<Point> Points, Color? Color)>();
        _metroStops = new HashSet<int>();
        foreach (Line line in Service.Lines)
        {
            if (line.Mode == TransitMode.Metro)
            {
                lines.Add((LineShape(line), LineColors.Of(line, 0)));
                _metroStops.UnionWith(line.StopIds);
            }
            else
            {
                lines.Add((LineShape(line), null));
            }
        }

        _network.SetLines(lines);
    }

    /// <summary>
    /// 一条线路在世界坐标里的形状：有沿路的形状就用它，没有就把有位置的站点依次连起来。
    /// </summary>
    /// <param name="line">线路。</param>
    /// <returns>依次连接的一串点。</returns>
    private List<Point> LineShape(Line line)
    {
        List<Point> points = new List<Point>();
        if (line.Path.Length >= 2)
        {
            foreach (GeoPoint point in line.Path)
            {
                points.Add(Project(point.Latitude, point.Longitude));
            }
        }
        else
        {
            foreach (int stopId in line.StopIds)
            {
                if (_stopPositions.TryGetValue(stopId, out Point position))
                {
                    points.Add(position);
                }
            }
        }

        return points;
    }

    /// <summary>
    /// 方案里一段乘车的形状：从整条线路的形状里截出“上车站到下车站”的那一截。
    /// <para>
    /// 做法：从线路的起点站开始，依次给每个站在线路形状上找一个最近的位置，
    /// 而且每个站只能在前一个站的位置之后找。这样环线、去了又折回来的线路也不会找错。
    /// 找到上车站和下车站的位置后，取它们之间的那些点。
    /// </para>
    /// </summary>
    /// <param name="segment">一段乘车。</param>
    /// <param name="boardIndex">上车站在线路里是第几站；-1 表示没找到。</param>
    /// <returns>这一段沿路的一串点；线路没有形状时退回到把这一段的站台直接连起来。</returns>
    private List<Point> SegmentShape(RideSegment segment, int boardIndex)
    {
        Line line = segment.Line;

        // 退路：这一段经过的站台直接连起来。
        List<Point> stopPoints = new List<Point>();
        for (int k = 0; k < segment.StopIds.Count; k++)
        {
            bool found = boardIndex >= 0
                ? TryGetPlatform(line, boardIndex + k, out Point position)
                : _stopPositions.TryGetValue(segment.StopIds[k], out position);
            if (found)
            {
                stopPoints.Add(position);
            }
        }

        if (line.Path.Length < 2 || boardIndex < 0)
        {
            return stopPoints;
        }

        List<Point> path = LineShape(line);
        int alightIndex = boardIndex + segment.StopIds.Count - 1;

        // 依次给第 0 站到下车站在形状上定位（用这条线路自己的站台）。fromPiece 是上一个站落在形状的第几小段上。
        int fromPiece = 0;
        int boardPiece = 0;
        Point boardPoint = default;
        Point alightPoint = default;
        for (int i = 0; i <= alightIndex; i++)
        {
            if (!TryGetPlatform(line, i, out Point stop))
            {
                // 这一段里有站点没有位置，没法定位，用退路。
                if (i >= boardIndex)
                {
                    return stopPoints;
                }

                continue;
            }

            Point nearest = NearestOnPath(path, stop, fromPiece, out fromPiece);
            if (i == boardIndex)
            {
                boardPiece = fromPiece;
                boardPoint = nearest;
            }

            alightPoint = nearest;
        }

        // 上车点 + 两个位置之间的那些形状点 + 下车点。
        List<Point> result = new List<Point>();
        result.Add(boardPoint);
        for (int k = boardPiece + 1; k <= fromPiece; k++)
        {
            result.Add(path[k]);
        }

        result.Add(alightPoint);
        return result;
    }

    /// <summary>
    /// 在线路的站点序列里找到这一段乘车是从第几站开始的。
    /// 不能只找上车站：环线会经过同一个站两次，要整段的站点都对得上才算。
    /// </summary>
    /// <param name="lineStops">整条线路的站点编号。</param>
    /// <param name="segmentStops">这一段乘车经过的站点编号。</param>
    /// <returns>上车站在线路里的下标；找不到返回 -1。</returns>
    private static int FindSegmentStart(int[] lineStops, List<int> segmentStops)
    {
        for (int start = 0; start + segmentStops.Count <= lineStops.Length; start++)
        {
            bool same = true;
            for (int k = 0; k < segmentStops.Count && same; k++)
            {
                same = lineStops[start + k] == segmentStops[k];
            }

            if (same)
            {
                return start;
            }
        }

        return -1;
    }

    /// <summary>
    /// 在折线上找离某个点最近的位置，只在第 fromPiece 小段及之后找。
    /// 折线的第 k 小段是指第 k 个点到第 k+1 个点之间的那条线段。
    /// </summary>
    /// <param name="path">折线。</param>
    /// <param name="point">要找的点。</param>
    /// <param name="fromPiece">从第几小段开始找。</param>
    /// <param name="piece">最近的位置落在第几小段上。</param>
    /// <returns>折线上最近的那个位置。</returns>
    private static Point NearestOnPath(List<Point> path, Point point, int fromPiece, out int piece)
    {
        Point best = path[Math.Min(fromPiece, path.Count - 1)];
        double bestDistance = double.MaxValue;
        piece = fromPiece;

        for (int k = fromPiece; k < path.Count - 1; k++)
        {
            // 点在线段 AB 上的“垂足”：先算垂足在 AB 上的比例 t（0 是 A，1 是 B），超出线段就取端点。
            Vector ab = path[k + 1] - path[k];
            double lengthSquared = ab.X * ab.X + ab.Y * ab.Y;
            double t = 0;
            if (lengthSquared > 0)
            {
                Vector ap = point - path[k];
                t = Math.Clamp((ap.X * ab.X + ap.Y * ab.Y) / lengthSquared, 0, 1);
            }

            Point foot = path[k] + ab * t;
            Vector gap = point - foot;
            double distance = gap.X * gap.X + gap.Y * gap.Y;
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = foot;
                piece = k;
            }
        }

        return best;
    }

    /// <summary>
    /// 重新算出要突出显示的折线，并让视野飞过去。
    /// 三种内容同时只显示一种，优先顺序是：方案、线路、站点。
    /// </summary>
    /// <param name="flyTo">是否让视野飞过去并重放画线动画；编辑线路时内容一点点变，不飞。</param>
    private void RebuildHighlight(bool flyTo = true)
    {
        _shapes = new List<List<Point>>();
        _shapeColors = new List<Color>();
        _shapeLines = new List<Line?>();
        _clickPoints = new List<(int StopId, Point World)>();
        _boardIndexes = new List<int>();
        _walks = new List<(Point From, Point To, int BeforeSegment)>();
        _routeParts.Clear();
        _segmentReach.Clear();
        _routeLength = 0;
        _backtracking = false;
        _markerShownAt.Clear();
        SetTimelineSegment(null);
        _shapesLength = 0;

        if (Plan != null)
        {
            // 方案：每一段乘车一条折线，颜色依次取。
            List<RideSegment> segments = Plan.Itinerary.Segments;
            for (int i = 0; i < segments.Count; i++)
            {
                Line line = segments[i].Line;
                int boardIndex = FindSegmentStart(line.StopIds, segments[i].StopIds);
                _boardIndexes.Add(boardIndex);

                AddShape(SegmentShape(segments[i], boardIndex), Plan.Colors[i], line);
                for (int k = 0; k < segments[i].StopIds.Count; k++)
                {
                    AddClickPoint(line, boardIndex < 0 ? -1 : boardIndex + k, segments[i].StopIds[k]);
                }
            }

            FindWalks(Plan);
            BuildRouteParts(segments.Count);
        }
        else if (FocusLine != null)
        {
            // 线路：整条线一条折线。
            AddShape(LineShape(FocusLine), LineColors.Of(FocusLine, 0), FocusLine);
            for (int k = 0; k < FocusLine.StopIds.Length; k++)
            {
                AddClickPoint(FocusLine, k, FocusLine.StopIds[k]);
            }
        }
        else if (FocusStop != null)
        {
            // 站点：经过它的每条线路各一条折线，颜色和面板上的色条一致。
            foreach (LineLink link in FocusStop.Lines)
            {
                AddShape(LineShape(link.Line), link.Color, link.Line);
            }

            AddClickPoint(null, -1, FocusStop.Stop.Id);
        }

        foreach (List<Point> shape in _shapes)
        {
            for (int k = 1; k < shape.Count; k++)
            {
                _shapesLength += Distance(shape[k - 1], shape[k]);
            }
        }

        if (!flyTo)
        {
            InvalidateVisual();
            return;
        }

        // 视野飞过去，到位以后再开始“画线”动画。
        _revealPending = true;
        if (Plan != null || FocusLine != null)
        {
            FlyToShapes();
        }
        else if (FocusStop != null && _stopPositions.TryGetValue(FocusStop.Stop.Id, out Point position))
        {
            FlyTo(position, WebMercator.ScaleOfZoom(Math.Max(Zoom, StopFocusZoom)));
        }

        RequestFrame();
    }

    /// <summary>
    /// 找出方案里要走路的几段，记进 <see cref="_walks"/>：
    /// 从起点走到第一个上车站、换乘时从下车站走到上车站、从最后的下车站走到终点；一段车都不坐时，从起点直接走到终点。
    /// 换乘时即使不算步行（同一个站），两个站台相距较远也画出来。
    /// </summary>
    /// <param name="plan">方案。</param>
    private void FindWalks(PlanViewModel plan)
    {
        List<RideSegment> segments = plan.Itinerary.Segments;
        Point? origin = PlaceWorld(plan.From);
        Point? destination = PlaceWorld(plan.To);

        if (segments.Count == 0)
        {
            if (origin is Point from && destination is Point to)
            {
                _walks.Add((from, to, 0));
            }

            return;
        }

        if (segments[0].WalkMetersBefore > 0 && origin is Point start && SegmentStop(0, 0, out Point firstBoard))
        {
            _walks.Add((start, firstBoard, 0));
        }

        for (int i = 1; i < segments.Count; i++)
        {
            if (SegmentStop(i - 1, segments[i - 1].StopIds.Count - 1, out Point alight)
                && SegmentStop(i, 0, out Point board)
                && (segments[i].WalkMetersBefore > 0 || ToMeters(Distance(alight, board)) > WalkDrawMeters))
            {
                _walks.Add((alight, board, i));
            }
        }

        int lastIndex = segments.Count - 1;
        if (plan.Itinerary.FinalWalkMeters > 0
            && destination is Point end
            && SegmentStop(lastIndex, segments[lastIndex].StopIds.Count - 1, out Point lastAlight))
        {
            _walks.Add((lastAlight, end, segments.Count));
        }
    }

    /// <summary>
    /// 起点或终点画在哪里（世界坐标）。
    /// </summary>
    /// <param name="place">起点或终点。</param>
    /// <returns>位置；没有位置（手动录入、没填经纬度的站）时返回 null。</returns>
    private static Point? PlaceWorld(Place place)
    {
        if (place.Location.Latitude == 0 && place.Location.Longitude == 0)
        {
            return null;
        }

        return Project(place.Location.Latitude, place.Location.Longitude);
    }

    /// <summary>
    /// 记下一个能点的站。
    /// </summary>
    /// <param name="line">它在哪条线路上；没有线路时为 null。</param>
    /// <param name="index">它是线路的第几站，用来找站台；-1 表示直接用站点的位置。</param>
    /// <param name="stopId">站点编号。</param>
    private void AddClickPoint(Line? line, int index, int stopId)
    {
        bool found = line != null && index >= 0
            ? TryGetPlatform(line, index, out Point world)
            : _stopPositions.TryGetValue(stopId, out world);
        if (found)
        {
            _clickPoints.Add((stopId, world));
        }
    }

    /// <summary>
    /// 加一条要突出显示的折线。
    /// </summary>
    /// <param name="shape">折线。</param>
    /// <param name="color">颜色。</param>
    /// <param name="line">它是哪条线路。</param>
    private void AddShape(List<Point> shape, Color color, Line? line)
    {
        _shapes.Add(shape);
        _shapeColors.Add(color);
        _shapeLines.Add(line);
    }

    // ------------------------------------------------------------ 视野和动画

    /// <summary>
    /// 地图上没被面板挡住、适合放路线的那块区域：避开左边的查询面板和浮在上面的其他面板（按它们现在的位置）。
    /// 站名写在圆点右边，所以右边多留一些。
    /// </summary>
    /// <returns>屏幕上的一块矩形。</returns>
    private Rect UsableArea()
    {
        // 整个地图四周留一圈空（右边多留给站名），再避开各个面板，面板外面也多留一点空。
        const double padding = 60;
        const double labelRoom = 100;
        Rect area = new Rect(Bounds.Size).Deflate(new Thickness(padding, padding, padding + labelRoom, padding));
        IEnumerable<Rect> obstacles = GlassAreas.Prepend(PanelArea)
            .Where(obstacle => obstacle.Width > 0 && obstacle.Height > 0)
            .Select(obstacle => obstacle.Inflate(padding / 2));
        return FloatingHost.LargestFreeArea(area, obstacles);
    }

    /// <summary>
    /// 让视野飞到“突出显示的折线正好全部落在可用区域里”的位置。
    /// </summary>
    private void FlyToShapes()
    {
        // 先求出所有点在世界坐标里的范围。
        double minX = double.MaxValue;
        double minY = double.MaxValue;
        double maxX = double.MinValue;
        double maxY = double.MinValue;
        List<Point> points = new List<Point>();
        foreach (List<Point> shape in _shapes)
        {
            points.AddRange(shape);
        }

        // 要走路的几段也要放进画面（起点终点是地图上的点时，它们不在任何线路上）。
        foreach ((Point from, Point to, _) in _walks)
        {
            points.Add(from);
            points.Add(to);
        }

        foreach (Point point in points)
        {
            minX = Math.Min(minX, point.X);
            maxX = Math.Max(maxX, point.X);
            minY = Math.Min(minY, point.Y);
            maxY = Math.Max(maxY, point.Y);
        }

        if (minX > maxX)
        {
            // 一个有位置的点都没有。
            return;
        }

        // 横向和纵向各算一个“刚好放下”的比例，取小的那个，两个方向就都放得下；再限制最多放大到多少。
        Rect area = UsableArea();
        double width = Math.Max(maxX - minX, 1e-9);
        double height = Math.Max(maxY - minY, 1e-9);
        double scale = Math.Min(Math.Min(area.Width / width, area.Height / height), WebMercator.ScaleOfZoom(MaxFitZoom));

        FlyTo(new Point((minX + maxX) / 2, (minY + maxY) / 2), scale);
    }

    /// <summary>
    /// 让视野飞到“某个世界坐标在可用区域正中、比例为 scale”的位置。关了动画或者控件还没显示时直接到位。
    /// </summary>
    /// <param name="world">目标的世界坐标。</param>
    /// <param name="scale">目标比例。</param>
    private void FlyTo(Point world, double scale)
    {
        if (Bounds.Width <= 0 || Bounds.Height <= 0)
        {
            return;
        }

        Rect area = UsableArea();
        _viewReady = true;
        _camera.Speed = Settings.AnimationSpeed;
        if (!Settings.Animate || TopLevel.GetTopLevel(this) == null)
        {
            _camera.CenterOn(world, scale, area.Center);
            InvalidateVisual();
            return;
        }

        _camera.FlyTo(world, scale, area.Center, Math.Min(area.Width, area.Height));
        RequestFrame();
    }

    /// <summary>
    /// 接下来的一小段时间里，每一帧都把地图整个重画一遍。
    /// <para>
    /// 为什么需要：框架为了省事，界面上只有一小块变了（比如鼠标移到一个按钮上，按钮变亮）时，只重画那一小块。
    /// 但毛玻璃是把后面的画面“模糊”出来的，模糊要用到周围的像素；只重画一小块时，周围的像素拿不到，
    /// 这一小块模糊出来的结果就和旁边不一样，看起来是一块一块的。
    /// 所以面板上有东西在变的时候，调用这个方法让地图整个重画，毛玻璃就是完整的。
    /// </para>
    /// </summary>
    /// <param name="seconds">持续多少秒。</param>
    public void KeepFresh(double seconds)
    {
        _freshUntil = Math.Max(_freshUntil, _camera.Now + seconds);
        RequestFrame();
    }

    /// <summary>
    /// “画线”动画的进度：0 是还没开始画，1 是全部画完。
    /// </summary>
    /// <returns>0 到 1 之间的进度。</returns>
    private double RevealProgress()
    {
        if (!Settings.Animate)
        {
            return 1;
        }

        if (_revealPending)
        {
            return 0;
        }

        double elapsed = (_camera.Now - _revealStart) * Math.Max(Settings.AnimationSpeed, 0.1);
        double seconds = RevealSeconds;
        if (_backtracking)
        {
            // 回溯：先停一下，再按设置的时长描线（都是一倍速时的秒数）。
            elapsed -= BacktrackPauseSeconds;
            seconds = Settings.BacktrackSeconds;
        }

        double t = Math.Clamp(elapsed / seconds, 0, 1);
        return Easing.CubicInOut(t);
    }

    /// <summary>
    /// 搜索过程动画要放多少秒：没有方案、关了回放或者关了动画时是 0。
    /// </summary>
    /// <returns>秒数。</returns>
    private double SearchSeconds()
    {
        if (Plan == null || !Settings.ShowSearch || !Settings.Animate)
        {
            return 0;
        }

        return Settings.SearchSeconds / Math.Max(Settings.AnimationSpeed, 0.1);
    }

    /// <summary>
    /// 搜索过程动画的进度：0 是还没开始，1 是已经搜到终点。
    /// </summary>
    /// <returns>0 到 1 之间的进度。</returns>
    private double SearchProgress()
    {
        if (!Settings.Animate)
        {
            return 1;
        }

        if (_revealPending)
        {
            return 0;
        }

        double seconds = SearchSeconds();
        return seconds <= 0 ? 1 : Math.Clamp((_camera.Now - _searchStart) / seconds, 0, 1);
    }

    /// <summary>
    /// 向框架申请“下一次刷新屏幕前叫我一声”。动画就是靠它一帧一帧往前走的。
    /// </summary>
    private void RequestFrame()
    {
        if (_frameRequested)
        {
            return;
        }

        TopLevel? window = TopLevel.GetTopLevel(this);
        if (window == null)
        {
            // 控件还没显示出来，没法做动画：当作画线动画已经结束。
            _revealPending = false;
            _revealStart = -1000;
            _searchStart = -1000;
            return;
        }

        _frameRequested = true;
        window.RequestAnimationFrame(OnFrame);
    }

    /// <summary>
    /// 每一帧调用一次：推进动画、重画；动画还没结束就接着申请下一帧。
    /// </summary>
    /// <param name="time">框架给的时间，这里用视野自己的计时，用不到它。</param>
    private void OnFrame(TimeSpan time)
    {
        _frameRequested = false;
        bool flying = _camera.Advance();

        // 视野到位了：先放搜索过程，放完再开始画线。
        if (!flying && _revealPending)
        {
            _revealPending = false;
            _searchStart = _camera.Now;
            _revealStart = _searchStart + SearchSeconds();
            _backtracking = Plan != null && Settings.ShowBacktrack && SearchSeconds() > 0;
            _markerShownAt.Clear();
        }

        double reveal = RevealProgress();
        UpdateTimeline(reveal);
        InvalidateVisual();

        if (flying || reveal < 1 || _camera.Now < _freshUntil || _camera.Now < _pulseUntil)
        {
            RequestFrame();
        }
    }

    // ------------------------------------------------------------ 鼠标操作

    /// <summary>
    /// 滚轮：以鼠标所在位置为中心放大或缩小。
    /// </summary>
    /// <param name="e">滚轮事件。</param>
    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        _camera.ZoomAbout(e.GetPosition(this), e.Delta.Y > 0 ? 1.25 : 1 / 1.25);
        InvalidateVisual();
        e.Handled = true;
    }

    /// <summary>
    /// 按下鼠标：左键开始拖动，记下起点。
    /// </summary>
    /// <param name="e">鼠标事件。</param>
    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        _camera.Stop();
        _dragStart = e.GetPosition(this);
        _offsetAtDragStart = _camera.Offset;

        // 捕获鼠标：拖出控件范围也能继续收到移动事件。
        e.Pointer.Capture(this);
    }

    /// <summary>
    /// 移动鼠标：正在拖动时，鼠标移动了多少，地图就跟着移动多少；
    /// 没在拖动时，鼠标移到能点的站点上就变成手的形状。
    /// </summary>
    /// <param name="e">鼠标事件。</param>
    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_dragStart is Point start)
        {
            _camera.Set(_camera.Scale, _offsetAtDragStart + (e.GetPosition(this) - start));
            InvalidateVisual();
        }
        else if (!IsPickingLocation)
        {
            Cursor = HitStop(e.GetPosition(this)) >= 0 ? HandCursor : null;
        }
    }

    /// <summary>
    /// 松开鼠标。左键：结束拖动，如果从按下到松开几乎没移动，就算一次点击，点中了站点就通知外面。
    /// 右键：通知外面弹出菜单。
    /// </summary>
    /// <param name="e">鼠标事件。</param>
    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        Point cursor = e.GetPosition(this);

        if (e.InitialPressMouseButton == MouseButton.Right)
        {
            GeoPoint location = Unproject(_camera.ToWorld(cursor));
            MapMenuRequested?.Invoke(HitStop(cursor), location.Latitude, location.Longitude);
            return;
        }

        bool isClick = _dragStart is Point start && Distance(start, cursor) < 4;
        _dragStart = null;
        e.Pointer.Capture(null);

        if (isClick && IsPickingLocation)
        {
            GeoPoint location = Unproject(_camera.ToWorld(cursor));
            LocationPicked?.Invoke(location.Latitude, location.Longitude);
        }
        else if (isClick)
        {
            int stopId = HitStop(cursor);
            if (stopId >= 0)
            {
                StopClicked?.Invoke(stopId);
            }
        }
    }

    /// <summary>
    /// 找出鼠标位置上的站点。
    /// 能点的站点有两种：突出显示的内容里的站点（任何时候都能点），
    /// 以及放大到显示站点圆点之后的所有站点。
    /// </summary>
    /// <param name="cursor">鼠标在控件里的位置。</param>
    /// <returns>离鼠标最近、而且在 <see cref="HitRadius"/> 以内的站点编号；没有返回 -1。</returns>
    private int HitStop(Point cursor)
    {
        int best = -1;
        double bestDistance = HitRadius;
        foreach ((int stopId, Point world) in _clickPoints)
        {
            double distance = Distance(ToScreen(world), cursor);
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = stopId;
            }
        }

        // 地图上画出来了的站也能点（放大以后公交站、稍远一些时地铁站）。
        foreach (KeyValuePair<int, Point> entry in _stopPositions)
        {
            if (!IsStopShown(entry.Key))
            {
                continue;
            }

            double distance = Distance(ToScreen(entry.Value), cursor);
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = entry.Key;
            }
        }

        return best;
    }

    // ------------------------------------------------------------ 画图

    /// <summary>
    /// 画出整个地图。每次需要刷新时框架都会调用它，从头画一遍。
    /// 后画的盖在先画的上面，所以顺序是：背景 → 底图 → 全部线路 → 站点 → 突出显示的内容 → 面板后面的毛玻璃。
    /// </summary>
    /// <param name="context">画图工具。</param>
    public override void Render(DrawingContext context)
    {
        if (!_viewReady && Bounds.Height > 0)
        {
            // 刚打开：原点（南京市中心）在控件正中，能看到主城。
            _camera.Set(WebMercator.ScaleOfZoom(InitialZoom), new Point(Bounds.Width / 2, Bounds.Height / 2));
            _viewReady = true;
        }

        // 背景。画了背景，整个控件范围才能收到鼠标事件；底图还没取到的地方也露出它。
        long start = Stopwatch.GetTimestamp();
        Rect all = new Rect(Bounds.Size);
        context.FillRectangle(BackgroundBrush, all);

        if (Settings.ShowTiles)
        {
            // 底图要的是“画面左上角对应世界的哪里”，再加回原点。
            Point topLeft = _camera.ToWorld(default) + Origin;
            _tiles.Draw(context, Bounds.Size, _camera.Scale, topLeft);

            // 调暗底图：在它上面盖一层半透明的背景色，亮度越低盖得越实。
            if (Settings.TileBrightness < 1)
            {
                using (context.PushOpacity(1 - Settings.TileBrightness))
                {
                    context.FillRectangle(BackgroundBrush, all);
                }
            }
        }

        // 全部线路：公交和地铁在同一个缓存图层里，每帧只贴一张图。
        // 有突出显示的内容时都画淡一些。“明显程度”只管公交，乘进公交线的颜色里；地铁由“显示地铁”单独控制。
        Color network = _shapes.Count == 0 ? NetworkColor : DimNetworkColor;
        _network.Color = Color.FromArgb((byte)(network.A * Math.Clamp(Settings.NetworkOpacity, 0, 1)), network.R, network.G, network.B);
        _network.Width = Settings.NetworkWidth;
        _network.AccentWidth = Settings.MetroWidth;
        _network.AccentOpacity = !Settings.ShowMetro ? 0 : _shapes.Count == 0 ? 0.95 : 0.35;
        Measure(0, ref start);
        double renderScaling = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
        _network.Draw(context, Bounds.Size, _camera.Scale, _camera.Offset, 1, renderScaling);

        Measure(1, ref start);
        DrawStops(context);
        Measure(2, ref start);

        double reveal = RevealProgress();
        if (Plan != null && Settings.ShowSearch)
        {
            // 播放中一帧一帧地画；同时让缓存图层在后台提前画好（不透明度 0），播完直接换上。
            // 播完以后：画路线的同时慢慢淡到“播完后保留”的程度，淡到 0 就不画了。
            UpdateSearchLayer(Plan);
            double progress = SearchProgress();
            double fade = progress < 1 ? 0 : 1 + ((Math.Clamp(Settings.SearchRemain, 0, 1) - 1) * reveal);
            if (progress < 1 || fade > 0)
            {
                _searchLayer.Draw(context, Bounds.Size, _camera.Scale, _camera.Offset, fade, renderScaling);
            }

            if (progress < 1)
            {
                DrawSearchPlaying(context, Plan.SearchOrder, progress);
            }
        }

        Measure(3, ref start);
        if (Plan != null)
        {
            DrawPlan(context, Plan.Itinerary, reveal);
        }
        else if (FocusLine != null)
        {
            DrawFocusLine(context, FocusLine, reveal);
        }
        else if (FocusStop != null)
        {
            DrawFocusStop(context, FocusStop.Stop, reveal);
        }

        // 正在编辑的站点的位置：一个黄色的圈（不写字，站名已经标在旁边了）。
        if (MarkerLocation is GeoPoint marker)
        {
            double radius = Settings.KeyStopSize + 2;
            context.DrawEllipse(null, new Pen(new SolidColorBrush(MarkerColor), 3), ToScreen(Project(marker.Latitude, marker.Longitude)), radius, radius);
        }

        Measure(4, ref start);
        if (Settings.ShowDiagnostics)
        {
            context.Custom(new RenderBackendProbe());
            DrawTimings(context);
        }

        // 最后把两块面板后面的画面模糊掉，做出毛玻璃的效果。
        float blur = (float)Settings.GlassBlur;
        float saturation = (float)Settings.GlassSaturation;
        context.Custom(new BackdropBlur(all, PanelArea, PanelCornerRadius, blur, saturation));
        foreach (Rect area in GlassAreas)
        {
            context.Custom(new BackdropBlur(all, area, PanelCornerRadius, blur, saturation));
        }
    }

    /// <summary>
    /// 一个站现在要不要画出来：地铁站和公交站各有自己的开关和起始缩放级别。
    /// </summary>
    /// <param name="stopId">站点编号。</param>
    /// <returns>要画返回 true。</returns>
    private bool IsStopShown(int stopId)
    {
        if (_metroStops.Contains(stopId))
        {
            return Settings.ShowMetro && Zoom >= Settings.MetroStopsMinZoom;
        }

        return Settings.ShowStops && Zoom >= Settings.StopsMinZoom;
    }

    /// <summary>
    /// 画站点。公交站是小圆点，地铁站是白色圆环（看得更远时就显示）；再放大就加上站名。
    /// 开关关着时不画；缩放级别不够时不画。
    /// </summary>
    /// <param name="context">画图工具。</param>
    private void DrawStops(DrawingContext context)
    {
        if (Service == null)
        {
            return;
        }

        // 只处理落在屏幕里、现在该画的站点。
        List<Stop> busStops = new List<Stop>();
        List<Stop> metroStops = new List<Stop>();
        Rect screen = new Rect(Bounds.Size);
        foreach (Stop stop in Service.Stops)
        {
            if (_stopPositions.TryGetValue(stop.Id, out Point position)
                && IsStopShown(stop.Id)
                && screen.Contains(ToScreen(position)))
            {
                (_metroStops.Contains(stop.Id) ? metroStops : busStops).Add(stop);
            }
        }

        double radius = Settings.StopDotSize;
        foreach (Stop stop in busStops)
        {
            context.DrawEllipse(StopBrush, null, ToScreen(_stopPositions[stop.Id]), radius, radius);
        }

        // 地铁站画在公交站上面：白底、深色边，比公交站大一圈。
        double metroRadius = Settings.StopDotSize + 1.5;
        Pen metroPen = new Pen(OutlineBrush, 1.5);
        foreach (Stop stop in metroStops)
        {
            context.DrawEllipse(Brushes.White, metroPen, ToScreen(_stopPositions[stop.Id]), metroRadius, metroRadius);
        }

        // 站名一个一个写，会和已经写了的站名重叠的就不写。
        // 这样站点稀的地方每个都有名字，密的地方显示其中一部分，再放大就都出来了。地铁站名先写，优先占位置。
        List<Rect> usedAreas = new List<Rect>();
        if (Zoom >= Settings.MetroNamesMinZoom)
        {
            foreach (Stop stop in metroStops)
            {
                DrawLabel(context, MetroStationName(stop.Name), ToScreen(_stopPositions[stop.Id]), Brushes.White, Settings.LabelSize + 1, usedAreas, true);
            }
        }

        if (Settings.ShowStopNames && Zoom >= Settings.NamesMinZoom)
        {
            foreach (Stop stop in busStops)
            {
                DrawLabel(context, stop.Name, ToScreen(_stopPositions[stop.Id]), LabelBrush, Settings.LabelSize, usedAreas, true);
            }
        }
    }

    /// <summary>
    /// 搜索过程的颜色分成几档：按被搜到的先后，从起点的蓝色渐变到终点的橙色。
    /// </summary>
    private const int SearchBands = 12;

    /// <summary>
    /// 搜索过程里，第 i 个被搜到的站属于哪一档颜色。
    /// </summary>
    /// <param name="i">第几个被搜到的。</param>
    /// <param name="count">一共搜到几个站。</param>
    /// <returns>档号，0 到 <see cref="SearchBands"/> − 1。</returns>
    private static int SearchBand(int i, int count)
    {
        return i * SearchBands / count;
    }

    /// <summary>
    /// 某一档的颜色。
    /// </summary>
    /// <param name="band">档号。</param>
    /// <returns>颜色。</returns>
    private static Color SearchColor(int band)
    {
        return Blend(OriginColor, DestinationColor, (double)band / (SearchBands - 1));
    }

    /// <summary>
    /// 播放中的搜索过程（“水漫”）：每一帧按进度画出已经搜到的站。
    /// 每个站和它是从哪个站坐车过来的之间连一条细线，合起来就是搜索树（走路过来的不连，否则一个站周围连成一圈“星星”，很乱）；
    /// 最新搜到的一批站画成黄色的大点，就是正在往外漫的“波前”。
    /// <para>
    /// 只在播放的那一两秒里这样一帧一帧地画；播完以后换成缓存图层（<see cref="UpdateSearchLayer"/>），拖动地图时不用再重画。
    /// 同一种颜色的点和线各合成一个图形，几千个站也只有几十次绘制。
    /// </para>
    /// </summary>
    /// <param name="context">画图工具。</param>
    /// <param name="order">按被搜到的先后排好的站。</param>
    /// <param name="progress">进度，0 到 1。</param>
    private void DrawSearchPlaying(DrawingContext context, List<SettledStop> order, double progress)
    {
        int shown = (int)Math.Ceiling(progress * order.Count);
        if (shown == 0)
        {
            return;
        }

        StreamGeometry[] dots = new StreamGeometry[SearchBands];
        StreamGeometry[] links = new StreamGeometry[SearchBands];
        StreamGeometryContext[] dotContexts = new StreamGeometryContext[SearchBands];
        StreamGeometryContext[] linkContexts = new StreamGeometryContext[SearchBands];
        for (int b = 0; b < SearchBands; b++)
        {
            dots[b] = new StreamGeometry();
            links[b] = new StreamGeometry();
            dotContexts[b] = dots[b].Open();
            linkContexts[b] = links[b].Open();
        }

        // 波前：最新搜到的一批站（占总数的 4%，至少 10 个）。
        int frontStart = Math.Max(0, shown - Math.Max(10, order.Count / 25));
        StreamGeometry front = new StreamGeometry();
        using (StreamGeometryContext frontContext = front.Open())
        {
            for (int i = 0; i < shown; i++)
            {
                if (!_stopPositions.TryGetValue(order[i].StopId, out Point world))
                {
                    continue;
                }

                // 点是长度为 0 的线段，用圆头描边画出来；这样点和线可以放进同一种图形里。
                Point point = ToScreen(world);
                int band = SearchBand(i, order.Count);
                dotContexts[band].BeginFigure(point, false);
                dotContexts[band].LineTo(point + new Point(0.01, 0));
                dotContexts[band].EndFigure(false);

                if (!order[i].Walked && _stopPositions.TryGetValue(order[i].FromStopId, out Point fromWorld))
                {
                    linkContexts[band].BeginFigure(ToScreen(fromWorld), false);
                    linkContexts[band].LineTo(point);
                    linkContexts[band].EndFigure(false);
                }

                if (i >= frontStart)
                {
                    frontContext.BeginFigure(point, false);
                    frontContext.LineTo(point + new Point(0.01, 0));
                    frontContext.EndFigure(false);
                }
            }
        }

        double dotSize = SearchDotSize();
        for (int b = 0; b < SearchBands; b++)
        {
            dotContexts[b].Dispose();
            linkContexts[b].Dispose();
            Color color = SearchColor(b);
            context.DrawGeometry(null, new Pen(new SolidColorBrush(color, 0.6), 1.5), links[b]);
            context.DrawGeometry(null, new Pen(new SolidColorBrush(color), dotSize, lineCap: PenLineCap.Round), dots[b]);
        }

        context.DrawGeometry(null, new Pen(FrontBrush, dotSize + 3, lineCap: PenLineCap.Round), front);
    }

    /// <summary>
    /// 搜索过程里站点圆点的直径（像素）。
    /// </summary>
    /// <returns>直径。</returns>
    private double SearchDotSize()
    {
        return Math.Max(Settings.StopDotSize * 2, 3);
    }

    /// <summary>
    /// 播完以后的搜索范围，放进缓存图层：每个搜到的站周围一块半透明的圆，连起来就是“被水淹过”的区域，
    /// 再加上坐车的搜索树和站点圆点。方案或者圆点大小变了才重新生成。
    /// </summary>
    /// <param name="plan">当前方案。</param>
    private void UpdateSearchLayer(PlanViewModel plan)
    {
        double dotSize = SearchDotSize();
        if (ReferenceEquals(_searchLayerPlan, plan) && _searchLayerDotSize == dotSize)
        {
            return;
        }

        _searchLayerPlan = plan;
        _searchLayerDotSize = dotSize;
        List<SettledStop> order = plan.SearchOrder;
        double radius = SearchAreaMeters / ToMeters(1);
        List<VectorShape> areas = new List<VectorShape>();
        List<VectorShape> links = new List<VectorShape>();
        List<VectorShape> dots = new List<VectorShape>();
        for (int b = 0; b < SearchBands; b++)
        {
            List<Point> points = new List<Point>();
            List<(Point From, Point To)> segments = new List<(Point From, Point To)>();
            for (int i = 0; i < order.Count; i++)
            {
                if (SearchBand(i, order.Count) != b || !_stopPositions.TryGetValue(order[i].StopId, out Point world))
                {
                    continue;
                }

                points.Add(world);
                if (!order[i].Walked && _stopPositions.TryGetValue(order[i].FromStopId, out Point from))
                {
                    segments.Add((from, world));
                }
            }

            Color color = SearchColor(b);
            areas.Add(VectorShape.Circles(points, radius, Color.FromArgb(0x30, color.R, color.G, color.B)));
            links.Add(VectorShape.Segments(segments, Color.FromArgb(0x99, color.R, color.G, color.B), 1.5));
            dots.Add(VectorShape.Dots(points, color, dotSize));
        }

        // 先画面，再画线，最后画点。
        _searchLayer.SetShapes(areas.Concat(links).Concat(dots).ToList());
    }

    /// <summary>
    /// 两种颜色按比例混合。
    /// </summary>
    /// <param name="a">比例为 0 时的颜色。</param>
    /// <param name="b">比例为 1 时的颜色。</param>
    /// <param name="t">比例，0 到 1。</param>
    /// <returns>混合后的颜色。</returns>
    private static Color Blend(Color a, Color b, double t)
    {
        return Color.FromRgb(
            (byte)(a.R + ((b.R - a.R) * t)),
            (byte)(a.G + ((b.G - a.G) * t)),
            (byte)(a.B + ((b.B - a.B) * t)));
    }

    /// <summary>
    /// 地铁站在地图上显示的名字：去掉数据里为了和公交站区分而加的“(地铁站)”，圆环已经说明它是地铁站了。
    /// </summary>
    /// <param name="name">站名。</param>
    /// <returns>地图上显示的名字。</returns>
    private static string MetroStationName(string name)
    {
        return name.Replace("(地铁站)", "");
    }

    /// <summary>
    /// 画突出显示的折线。reveal 小于 1 时只画前面的一部分，一帧比一帧多，看起来就是线从起点画向终点。
    /// 站点页里鼠标指着某条线路时，那一条画粗、其他的变淡。
    /// </summary>
    /// <param name="context">画图工具。</param>
    /// <param name="reveal">画到了全长的几分之几，0 到 1。</param>
    /// <param name="width">线宽，像素。</param>
    private void DrawShapes(DrawingContext context, double reveal, double width)
    {
        // budget 是还能画多长（世界坐标），每画一小段就扣掉这一小段的长度，扣完为止。
        double budget = _shapesLength * reveal;
        bool partial = reveal < 1;

        // 被指着的那条最后画，盖在其他线上面。
        List<int> order = new List<int>();
        int hovered = -1;
        for (int i = 0; i < _shapes.Count; i++)
        {
            if (HoveredLine != null && _shapeLines[i] == HoveredLine)
            {
                hovered = i;
            }
            else
            {
                order.Add(i);
            }
        }

        if (hovered >= 0)
        {
            order.Add(hovered);
        }

        foreach (int i in order)
        {
            List<Point> shape = _shapes[i];
            if (shape.Count < 2)
            {
                continue;
            }

            // 把这条折线换成屏幕坐标，连起来。
            StreamGeometry geometry = new StreamGeometry();
            using (StreamGeometryContext pen = geometry.Open())
            {
                pen.BeginFigure(ToScreen(shape[0]), false);
                for (int k = 1; k < shape.Count; k++)
                {
                    double piece = Distance(shape[k - 1], shape[k]);
                    if (partial && piece >= budget)
                    {
                        // 这一小段画不完：只画到它中间的某个位置，然后停下。
                        double part = piece > 0 ? budget / piece : 0;
                        pen.LineTo(ToScreen(shape[k - 1] + (shape[k] - shape[k - 1]) * part));
                        budget = 0;
                        break;
                    }

                    pen.LineTo(ToScreen(shape[k]));
                    budget -= piece;
                }

                pen.EndFigure(false);
            }

            double lineWidth = i == hovered ? width * 1.6 : width;
            double opacity = hovered >= 0 && i != hovered ? 0.25 : 1;

            using (context.PushOpacity(opacity))
            {
                DrawRideShape(context, geometry, _shapeColors[i], lineWidth);
            }

            if (partial && budget <= 0)
            {
                break;
            }
        }
    }

    /// <summary>画一段乘车线，先画宽一些的深色描边。</summary>
    /// <param name="context">画图工具。</param>
    /// <param name="geometry">屏幕坐标下的折线。</param>
    /// <param name="color">线路颜色。</param>
    /// <param name="width">线路宽度。</param>
    private static void DrawRideShape(DrawingContext context, StreamGeometry geometry, Color color, double width)
    {
        Pen outline = new Pen(OutlineBrush, width + 3.5, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
        Pen line = new Pen(new SolidColorBrush(color), width, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
        context.DrawGeometry(null, outline, geometry);
        context.DrawGeometry(null, line, geometry);
    }

    /// <summary>
    /// 把方案按出行顺序排成一段一段（步行、乘车交替），记进 <see cref="_routeParts"/>，
    /// 同时算出每段乘车的上车站、下车站离起点多远，记进 <see cref="_segmentReach"/>。
    /// </summary>
    /// <param name="count">方案有几段乘车。</param>
    private void BuildRouteParts(int count)
    {
        int walk = 0;
        double travel = 0;
        double ride = 0;
        for (int i = 0; i <= count; i++)
        {
            // 第 i 段乘车之前要走的路（i 等于段数时是最后走到终点的那段）。
            while (walk < _walks.Count && _walks[walk].BeforeSegment == i)
            {
                (Point from, Point to, _) = _walks[walk];
                walk++;
                double meters = Distance(from, to);
                _routeParts.Add(new RoutePart(new[] { from, to }, meters, -1));
                travel += meters;
            }

            if (i == count)
            {
                break;
            }

            List<Point> shape = _shapes[i];
            double length = 0;
            for (int k = 1; k < shape.Count; k++)
            {
                length += Distance(shape[k - 1], shape[k]);
            }

            if (length > 0)
            {
                _routeParts.Add(new RoutePart(shape, length, i));
            }

            _segmentReach.Add((ride, ride + length, travel, travel + length));
            ride += length;
            travel += length;
        }

        _routeLength = travel;
    }

    /// <summary>
    /// 路线上的一个位置在画线动画进行到多少时被画到，0 到 1。
    /// 正着画时只算乘车线（和 <see cref="DrawShapes"/> 一致）；从终点回溯时连步行一起算，并且倒过来。
    /// </summary>
    /// <param name="ride">离起点多远，只算乘车线。</param>
    /// <param name="travel">离起点多远，步行也算。</param>
    /// <returns>被画到时的进度。</returns>
    private double Reach(double ride, double travel)
    {
        if (_backtracking)
        {
            return _routeLength <= 0 ? 0 : (_routeLength - travel) / _routeLength;
        }

        return _shapesLength <= 0 ? 0 : ride / _shapesLength;
    }

    /// <summary>
    /// 站点标记在 <see cref="_markerShownAt"/> 里用的键：起点 -1，终点 -2，第 i 段的上车站 2i，下车站 2i+1。
    /// </summary>
    /// <param name="segment">第几段乘车；起点、终点不用。</param>
    /// <param name="alight">是不是下车站。</param>
    /// <returns>键。</returns>
    private static int MarkerKey(int segment, bool alight)
    {
        return (2 * segment) + (alight ? 1 : 0);
    }

    /// <summary>
    /// 左侧时间轴跟着画线走：画到哪一段乘车，就标亮哪一段。没开这个选项、没在画线时不标。
    /// </summary>
    /// <param name="reveal">画线动画的进度。</param>
    private void UpdateTimeline(double reveal)
    {
        SegmentViewModel? segment = null;
        if (Settings.TimelineFollow && Settings.Animate && Plan is PlanViewModel plan
            && reveal > 0 && reveal < 1 && SearchProgress() >= 1)
        {
            // 线头现在离起点多远：正着画是乘车线的长度，回溯是从全长往回减。
            double front = _backtracking ? _routeLength * (1 - reveal) : _shapesLength * reveal;
            for (int i = 0; i < _segmentReach.Count && i < plan.Segments.Count; i++)
            {
                (double rideBoard, double rideAlight, double travelBoard, double travelAlight) = _segmentReach[i];
                double from = _backtracking ? travelBoard : rideBoard;
                double to = _backtracking ? travelAlight : rideAlight;
                if (front >= from && front <= to)
                {
                    segment = plan.Segments[i];
                    break;
                }
            }
        }

        SetTimelineSegment(segment);
    }

    /// <summary>
    /// 换一个标亮的时间轴段。
    /// </summary>
    /// <param name="segment">要标亮的乘车段；null 表示都不标。</param>
    private void SetTimelineSegment(SegmentViewModel? segment)
    {
        if (_timelineSegment == segment)
        {
            return;
        }

        if (_timelineSegment != null)
        {
            _timelineSegment.IsBacktracking = false;
        }

        _timelineSegment = segment;
        if (segment != null)
        {
            segment.IsBacktracking = true;
        }
    }

    /// <summary>
    /// 从终点往回画路线：画出离终点 reveal 比例以内的部分（乘车线和步行虚线都有），线头上画一个发光的点。
    /// 这就是算法找到终点后，沿着“前一个节点”一路倒推回起点的过程。
    /// </summary>
    /// <param name="context">画图工具。</param>
    /// <param name="reveal">回溯的进度，0 到 1。</param>
    private void DrawBacktrack(DrawingContext context, double reveal)
    {
        double remaining = _routeLength * reveal;
        Point? head = null;
        Color headColor = DestinationColor;
        for (int p = _routeParts.Count - 1; p >= 0 && remaining > 0; p--)
        {
            RoutePart part = _routeParts[p];
            double take = Math.Min(remaining, part.Distance);
            IReadOnlyList<Point> points = part.Points;
            if (part.RideIndex < 0)
            {
                // 步行：从这段的终点往回画一截虚线。
                Point end = points[1];
                Point tip = end + ((points[0] - end) * (part.Distance > 0 ? take / part.Distance : 0));
                DrawWalk(context, tip, end);
                head = tip;
                headColor = Colors.White;
            }
            else
            {
                Color color = _shapeColors[part.RideIndex];
                DrawRideShape(context, PartFromEnd(points, take, out Point tip), color, Settings.RouteWidth);
                head = tip;
                headColor = color;
            }

            remaining -= part.Distance;
        }

        if (head is Point world && reveal < 1)
        {
            Point center = ToScreen(world);
            context.DrawEllipse(new SolidColorBrush(headColor, 0.35), null, center, 13, 13);
            context.DrawEllipse(Brushes.White, new Pen(new SolidColorBrush(headColor), 2), center, 5, 5);
        }
    }

    /// <summary>
    /// 从折线的终点往回取一截，换成屏幕坐标。
    /// </summary>
    /// <param name="points">折线（世界坐标，按出行方向）。</param>
    /// <param name="length">取多长（世界坐标）。</param>
    /// <param name="tip">取到的那一头（世界坐标），也就是线头的位置。</param>
    /// <returns>屏幕坐标的折线。</returns>
    private StreamGeometry PartFromEnd(IReadOnlyList<Point> points, double length, out Point tip)
    {
        StreamGeometry geometry = new StreamGeometry();
        tip = points[^1];
        using StreamGeometryContext pen = geometry.Open();
        pen.BeginFigure(ToScreen(tip), false);
        for (int i = points.Count - 1; i > 0; i--)
        {
            double piece = Distance(points[i], points[i - 1]);
            if (piece >= length)
            {
                tip = points[i] + ((points[i - 1] - points[i]) * (piece > 0 ? length / piece : 0));
                pen.LineTo(ToScreen(tip));
                break;
            }

            tip = points[i - 1];
            pen.LineTo(ToScreen(tip));
            length -= piece;
        }

        pen.EndFigure(false);
        return geometry;
    }

    /// <summary>
    /// 画方案上的一个关键站点（起点、上车、换乘、下车、终点），按设置决定什么时候出现、要不要闪一下：
    /// <list type="bullet">
    /// <item>“站点标记随线出现”关着：一直显示（原来的样子）。</item>
    /// <item>开着：线画到这一站时才出现。</item>
    /// <item>线画到这一站时（开着上一项，或者在从终点回溯），圆点放大一下再缩回，外面一圈光环扩散开。</item>
    /// </list>
    /// </summary>
    /// <param name="context">画图工具。</param>
    /// <param name="key">这个标记的键，见 <see cref="MarkerKey"/>。</param>
    /// <param name="world">位置（世界坐标）。</param>
    /// <param name="color">圆点边框的颜色。</param>
    /// <param name="text">旁边写的字。</param>
    /// <param name="reach">画线进度到多少时画到这一站，见 <see cref="Reach"/>。</param>
    /// <param name="reached">画线现在画到了多少；还在放搜索过程时是 -1。</param>
    /// <param name="usedAreas">已经写了字的位置。</param>
    private void DrawRouteMarker(
        DrawingContext context, int key, Point world, Color color, string text, double reach, double reached, List<Rect> usedAreas)
    {
        bool follow = Settings.MarkersFollowLine && Settings.Animate;
        bool hit = reached >= reach - 1e-9;
        if (follow && !hit)
        {
            return;
        }

        double grow = 1;
        if (hit && (follow || _backtracking) && Settings.Animate)
        {
            if (!_markerShownAt.TryGetValue(key, out double shownAt))
            {
                // 第一次画到：动画还在放才闪，动画早放完（比如只是挪了地图）就不闪。
                double speed = Math.Max(Settings.AnimationSpeed, 0.1);
                double length = (_backtracking ? BacktrackPauseSeconds + Settings.BacktrackSeconds : RevealSeconds) / speed;
                shownAt = _camera.Now <= _revealStart + length + 0.1 ? _camera.Now : -1000;
                _markerShownAt[key] = shownAt;
                _pulseUntil = Math.Max(_pulseUntil, shownAt + PulseSeconds);
                RequestFrame();
            }

            double pulse = (_camera.Now - shownAt) / PulseSeconds;
            if (pulse >= 0 && pulse < 1)
            {
                double fade = 1 - pulse;
                double radius = Settings.KeyStopSize + 4 + (30 * pulse);
                context.DrawEllipse(null, new Pen(new SolidColorBrush(color, fade), 1 + (3 * fade)), ToScreen(world), radius, radius);
                grow = 1 + (0.6 * fade * fade);
            }
        }

        DrawMarker(context, world, color, text, usedAreas, grow);
    }

    /// <summary>
    /// 画选中的方案：每一段乘车一种颜色的粗线，途经站画小圆点，
    /// 上车、换乘、下车的站画大圆点并标出站名。
    /// </summary>
    /// <param name="context">画图工具。</param>
    /// <param name="plan">方案。</param>
    /// <param name="reveal">“画线”动画的进度。</param>
    private void DrawPlan(DrawingContext context, Itinerary plan, double reveal)
    {
        bool searching = SearchProgress() < 1;
        if (_backtracking && reveal < 1)
        {
            // 从终点回溯：搜索过程放完以后，线从终点往回长；途经站等全部画完再画。
            if (!searching)
            {
                DrawBacktrack(context, reveal);
            }
        }
        else
        {
            DrawPlanLines(context, plan, reveal);
        }

        DrawPlanMarkers(context, plan, searching ? -1 : reveal);
    }

    /// <summary>
    /// 画方案的线：乘车线（按进度画出一部分）、途经站的小圆点、步行虚线。
    /// </summary>
    /// <param name="context">画图工具。</param>
    /// <param name="plan">方案。</param>
    /// <param name="reveal">“画线”动画的进度。</param>
    private void DrawPlanLines(DrawingContext context, Itinerary plan, double reveal)
    {
        // 第一遍：线。
        DrawShapes(context, reveal, Settings.RouteWidth);

        // 第二遍：途经站的小圆点（画在这条线路自己的站台上）。放在线的后面画，圆点才不会被别的段的线盖住。
        for (int i = 0; i < plan.Segments.Count; i++)
        {
            RideSegment segment = plan.Segments[i];
            for (int k = 1; k < segment.StopIds.Count - 1; k++)
            {
                if (SegmentStop(i, k, out Point position))
                {
                    DrawRouteStop(context, ToScreen(position));
                }
            }
        }

        // 第三遍：要走路的几段，画成虚线。
        foreach ((Point from, Point to, _) in _walks)
        {
            DrawWalk(context, from, to);
        }
    }

    /// <summary>
    /// 画方案的关键站点：起点、上车、换乘、下车、终点，大圆点加文字。什么时候出现见 <see cref="DrawRouteMarker"/>。
    /// </summary>
    /// <param name="context">画图工具。</param>
    /// <param name="plan">方案。</param>
    /// <param name="reached">画线画到了多少；还在放搜索过程时是 -1。</param>
    private void DrawPlanMarkers(DrawingContext context, Itinerary plan, double reached)
    {
        // 第四遍：起点、上车、换乘、下车、终点，大圆点加文字。
        // 开头要先走一段时，起点和上车站分开标；结尾要走一段时，下车站和终点分开标。
        // usedAreas 记下已经写了字的位置，后面的文字和它们重叠时往下挪。
        List<Rect> usedAreas = new List<Rect>();
        int count = plan.Segments.Count;
        bool walkAtStart = count == 0 || plan.Segments[0].WalkMetersBefore > 0;
        bool walkAtEnd = count == 0 || plan.FinalWalkMeters > 0;
        PlanViewModel view = Plan!;

        if (walkAtStart && PlaceWorld(view.From) is Point origin)
        {
            DrawRouteMarker(context, -1, origin, OriginColor, "起 " + view.From.Name, Reach(0, 0), reached, usedAreas);
        }

        for (int i = 0; i < count && i < _segmentReach.Count && Service != null; i++)
        {
            RideSegment segment = plan.Segments[i];
            Color color = Plan!.Colors[i];
            (double rideBoard, double rideAlight, double travelBoard, double travelAlight) = _segmentReach[i];
            string boardWord = i > 0 ? "换乘 " : walkAtStart ? "上车 " : "起 ";
            if (SegmentStop(i, 0, out Point board))
            {
                string text = boardWord + Service.GetStopName(segment.StopIds[0]);
                DrawRouteMarker(context, MarkerKey(i, false), board, color, text, Reach(rideBoard, travelBoard), reached, usedAreas);
            }

            int last = segment.StopIds.Count - 1;
            if (i == count - 1 && SegmentStop(i, last, out Point alight))
            {
                string text = (walkAtEnd ? "下车 " : "终 ") + Service.GetStopName(segment.StopIds[last]);
                DrawRouteMarker(context, MarkerKey(i, true), alight, color, text, Reach(rideAlight, travelAlight), reached, usedAreas);
            }
        }

        if (walkAtEnd && PlaceWorld(view.To) is Point destination)
        {
            string text = "终 " + view.To.Name;
            DrawRouteMarker(context, -2, destination, DestinationColor, text, Reach(_shapesLength, _routeLength), reached, usedAreas);
        }
    }

    /// <summary>
    /// 方案第 segmentIndex 段的第 k 站画在哪里：这条线路自己的站台；找不到站台时用站点的位置。
    /// </summary>
    /// <param name="segmentIndex">第几段乘车。</param>
    /// <param name="k">这一段里的第几站，0 是上车站。</param>
    /// <param name="world">位置（世界坐标）。</param>
    /// <returns>有位置返回 true。</returns>
    private bool SegmentStop(int segmentIndex, int k, out Point world)
    {
        RideSegment segment = Plan!.Itinerary.Segments[segmentIndex];
        int boardIndex = segmentIndex < _boardIndexes.Count ? _boardIndexes[segmentIndex] : -1;
        if (boardIndex >= 0)
        {
            return TryGetPlatform(segment.Line, boardIndex + k, out world);
        }

        return _stopPositions.TryGetValue(segment.StopIds[k], out world);
    }

    /// <summary>
    /// 画一段步行：两个站台之间的白色虚线。
    /// </summary>
    /// <param name="context">画图工具。</param>
    /// <param name="from">从哪里走（世界坐标）。</param>
    /// <param name="to">走到哪里（世界坐标）。</param>
    private void DrawWalk(DrawingContext context, Point from, Point to)
    {
        // 虚线的长短按线宽的倍数算：画 1 份、空 1.6 份，圆头，看起来是一串点。
        Pen dots = new Pen(Brushes.White, 3, new DashStyle(new double[] { 0.1, 1.8 }, 0), PenLineCap.Round);
        context.DrawLine(new Pen(OutlineBrush, 6, lineCap: PenLineCap.Round), ToScreen(from), ToScreen(to));
        context.DrawLine(dots, ToScreen(from), ToScreen(to));
    }

    /// <summary>
    /// 画选中的线路：一条粗线，每个站一个小圆点，起点站和终点站画大圆点；
    /// 其余站名能写下的就写，会和别的站名重叠的不写。
    /// </summary>
    /// <param name="context">画图工具。</param>
    /// <param name="line">线路。</param>
    /// <param name="reveal">“画线”动画的进度。</param>
    private void DrawFocusLine(DrawingContext context, Line line, double reveal)
    {
        DrawShapes(context, reveal, Settings.RouteWidth);

        int last = line.StopIds.Length - 1;
        for (int k = 1; k < last; k++)
        {
            if (TryGetPlatform(line, k, out Point position))
            {
                DrawRouteStop(context, ToScreen(position));
            }
        }

        // 先写起点和终点，它们优先占位置；再写中间的站名。
        List<Rect> usedAreas = new List<Rect>();
        Color color = LineColors.Of(line, 0);
        if (TryGetPlatform(line, 0, out Point first))
        {
            DrawKeyStop(context, first, line.StopIds[0], color, "起 ", usedAreas);
        }

        if (TryGetPlatform(line, last, out Point end))
        {
            DrawKeyStop(context, end, line.StopIds[last], color, "终 ", usedAreas);
        }

        for (int k = 1; k < last && Service != null; k++)
        {
            if (TryGetPlatform(line, k, out Point position))
            {
                string name = Service.GetStopName(line.StopIds[k]);
                DrawLabel(context, name, ToScreen(position), LabelBrush, Settings.LabelSize, usedAreas, true);
            }
        }
    }

    /// <summary>
    /// 画选中的站点：经过它的线路各用一种颜色画成细一些的线，站点本身画一个大圆点加站名，
    /// 刚对准时有一圈向外扩散的光环。
    /// </summary>
    /// <param name="context">画图工具。</param>
    /// <param name="stop">站点。</param>
    /// <param name="reveal">动画的进度，这里用来画光环。</param>
    private void DrawFocusStop(DrawingContext context, Stop stop, double reveal)
    {
        DrawShapes(context, 1, Settings.RouteWidth * 0.6);

        if (!_stopPositions.TryGetValue(stop.Id, out Point position))
        {
            return;
        }

        Point center = ToScreen(position);
        Color color = LineColors.Palette[0];
        double radius = Settings.KeyStopSize + 1;
        if (reveal < 1)
        {
            // 光环：半径越来越大，同时越来越淡。
            Pen ring = new Pen(new SolidColorBrush(color, 1 - reveal), 2.5);
            context.DrawEllipse(null, ring, center, radius + 30 * reveal, radius + 30 * reveal);
        }

        context.DrawEllipse(Brushes.White, new Pen(new SolidColorBrush(color), 3.5), center, radius, radius);
        DrawLabel(context, stop.Name, center, Brushes.White, Settings.KeyLabelSize + 1);
    }

    /// <summary>
    /// 画路线上的一个途经站：深色描边的白色小圆点。
    /// </summary>
    /// <param name="context">画图工具。</param>
    /// <param name="center">圆心（屏幕坐标）。</param>
    private void DrawRouteStop(DrawingContext context, Point center)
    {
        double radius = Settings.RouteStopSize;
        context.DrawEllipse(OutlineBrush, null, center, radius + 1.2, radius + 1.2);
        context.DrawEllipse(Brushes.White, null, center, radius, radius);
    }

    /// <summary>
    /// 画一个关键站点（上车、换乘、下车，或线路的起点终点）：白底彩边的大圆点，旁边写站名。
    /// </summary>
    /// <param name="context">画图工具。</param>
    /// <param name="world">画在哪里（世界坐标），一般是线路自己的站台。</param>
    /// <param name="stopId">站点编号，用来取站名。</param>
    /// <param name="color">圆点边框的颜色。</param>
    /// <param name="prefix">写在站名前面的字：“起”“换乘”“终”。</param>
    /// <param name="usedAreas">已经写了字的位置，用来避开重叠。</param>
    private void DrawKeyStop(DrawingContext context, Point world, int stopId, Color color, string prefix, List<Rect> usedAreas)
    {
        if (Service == null)
        {
            return;
        }

        DrawMarker(context, world, color, prefix + Service.GetStopName(stopId), usedAreas);
    }

    /// <summary>
    /// 画一个大圆点（白底彩边），旁边写一行字。
    /// </summary>
    /// <param name="context">画图工具。</param>
    /// <param name="world">画在哪里（世界坐标）。</param>
    /// <param name="color">圆点边框的颜色。</param>
    /// <param name="text">文字。</param>
    /// <param name="usedAreas">已经写了字的位置，用来避开重叠。</param>
    /// <param name="grow">圆点放大的倍数，1 是正常大小；刚出现时会大一下再缩回。</param>
    private void DrawMarker(DrawingContext context, Point world, Color color, string text, List<Rect> usedAreas, double grow = 1)
    {
        Point center = ToScreen(world);
        double radius = Settings.KeyStopSize * grow;
        context.DrawEllipse(Brushes.White, new Pen(new SolidColorBrush(color), 3), center, radius, radius);
        DrawLabel(context, text, center, Brushes.White, Settings.KeyLabelSize, usedAreas);
    }

    /// <summary>
    /// 在一个点的右边写一行字，字下面垫一块半透明的深色底，压在线上也看得清。
    /// </summary>
    /// <param name="context">画图工具。</param>
    /// <param name="text">文字。</param>
    /// <param name="anchor">文字标注的那个点。</param>
    /// <param name="brush">文字颜色。</param>
    /// <param name="size">字号。</param>
    /// <param name="usedAreas">已经写了字的位置；传了的话会避开它们，并把这次写的位置加进去。</param>
    /// <param name="skipIfCrowded">和已有的文字重叠时怎么办：true 是这一行不写了，false 是往下挪到不重叠的地方再写。</param>
    private static void DrawLabel(
        DrawingContext context,
        string text,
        Point anchor,
        IBrush brush,
        double size,
        List<Rect>? usedAreas = null,
        bool skipIfCrowded = false)
    {
        FormattedText formatted = new FormattedText(
            text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, LabelTypeface, size, brush);
        Point origin = new Point(anchor.X + 12, anchor.Y - formatted.Height / 2);
        Rect back = new Rect(origin.X - 3, origin.Y - 1, formatted.Width + 6, formatted.Height + 2);

        if (usedAreas != null)
        {
            if (skipIfCrowded && usedAreas.Exists(used => used.Intersects(back)))
            {
                return;
            }

            // 和已有的文字重叠就往下挪一行，直到不重叠。两个换乘站挨得很近时会用到。
            while (usedAreas.Exists(used => used.Intersects(back)))
            {
                origin = new Point(origin.X, origin.Y + back.Height);
                back = new Rect(back.X, back.Y + back.Height, back.Width, back.Height);
            }

            usedAreas.Add(back);
        }

        context.DrawRectangle(LabelBackBrush, null, back, 3, 3);
        context.DrawText(formatted, origin);
    }

    /// <summary>
    /// 选择底图：有 CARTO 的密钥就用 CARTO 的深色底图，否则用 OpenStreetMap 的。
    /// 密钥先看环境变量 BUSROUTE_CARTO_KEY，再看程序旁边的 carto.key 文件。
    /// </summary>
    /// <returns>瓦片来源。</returns>
    private static TileSource ChooseBasemap()
    {
        string? key = Environment.GetEnvironmentVariable("BUSROUTE_CARTO_KEY");
        string file = Path.Combine(AppContext.BaseDirectory, "carto.key");
        if (string.IsNullOrWhiteSpace(key) && File.Exists(file))
        {
            key = File.ReadAllText(file);
        }

        return string.IsNullOrWhiteSpace(key) ? TileSource.OpenStreetMap() : TileSource.Carto(key.Trim());
    }
}