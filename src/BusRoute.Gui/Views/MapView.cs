using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;

using BusRoute.Core;
using BusRoute.Core.Model;
using BusRoute.Core.Routing;
using BusRoute.Gui.ViewModels;

using SkiaSharp;

namespace BusRoute.Gui.Views;

/// <summary>
/// 线网地图：自己画的控件。最下面是底图（<see cref="TileLayer"/>），上面把所有线路画成细线，
/// 要突出显示的内容（一个乘车方案、一条线路或一个站点）用彩色画在最上面。
/// 支持滚轮缩放、按住拖动、点击站点；视野自动移动时有一段“飞过去”的动画（<see cref="FlyTo"/>）。
/// <para>
/// 整个控件只有两步换算：
/// 经纬度 → 世界坐标（<see cref="Project"/>，固定不变），
/// 世界坐标 → 屏幕像素（乘以 <see cref="_scale"/> 再加 <see cref="_offset"/>）。
/// 缩放就是改 _scale，拖动就是改 _offset，改完让框架重新调用 <see cref="Render"/>。
/// </para>
/// </summary>
public class MapView : Control
{
    /// <summary>公交服务，从它取所有线路和站点。由界面绑定传进来。</summary>
    public static readonly StyledProperty<TransitService?> ServiceProperty =
        AvaloniaProperty.Register<MapView, TransitService?>(nameof(Service));

    /// <summary>要高亮显示的方案；没有选中方案时为 null。由界面绑定传进来。</summary>
    public static readonly StyledProperty<PlanViewModel?> PlanProperty =
        AvaloniaProperty.Register<MapView, PlanViewModel?>(nameof(Plan));

    /// <summary>要突出显示的一条线路（“线路”页选中的）；没有时为 null。</summary>
    public static readonly StyledProperty<Line?> FocusLineProperty =
        AvaloniaProperty.Register<MapView, Line?>(nameof(FocusLine));

    /// <summary>要突出显示的一个站点（“站点”页选中的）；没有时为 null。</summary>
    public static readonly StyledProperty<Stop?> FocusStopProperty =
        AvaloniaProperty.Register<MapView, Stop?>(nameof(FocusStop));

    /// <summary>浮在地图上的查询面板占的区域。地图在它后面画毛玻璃，对准路线时避开它。</summary>
    public static readonly StyledProperty<Rect> PanelAreaProperty =
        AvaloniaProperty.Register<MapView, Rect>(nameof(PanelArea));

    /// <summary>右上角显示设置面板占的区域，地图也在它后面画毛玻璃。</summary>
    public static readonly StyledProperty<Rect> SettingsAreaProperty =
        AvaloniaProperty.Register<MapView, Rect>(nameof(SettingsArea));

    /// <summary>显示设置。由界面绑定传进来，里面的值一变地图就重画。</summary>
    public static readonly StyledProperty<MapSettings> SettingsProperty =
        AvaloniaProperty.Register<MapView, MapSettings>(nameof(Settings), new MapSettings());

    /// <summary>查询面板的圆角半径，毛玻璃的形状要和它一致。</summary>
    private const float PanelCornerRadius = 16;

    /// <summary>毛玻璃后面的画面颜色加浓多少倍。模糊会让颜色发灰，加浓一些更有玻璃的质感。</summary>
    private const float GlassSaturation = 1.6f;

    /// <summary>刚打开时的缩放级别（和底图瓦片的级别是同一个意思），11.5 级正好看到南京主城。</summary>
    private const double InitialZoom = 11.5;

    /// <summary>最小的缩放级别。</summary>
    private const double MinZoom = 8;

    /// <summary>最大的缩放级别。</summary>
    private const double MaxZoom = 18;

    /// <summary>自动对准路线时最多放大到这一级，免得很短的路线被放得过大。</summary>
    private const double MaxFitZoom = 16;

    /// <summary>缩放级别小于这个值时不画站点圆点（看全城时站点太密）。</summary>
    private const double ShowStopsZoom = 13.5;

    /// <summary>缩放级别达到这个值才显示站名。</summary>
    private const double ShowStopNamesZoom = 15;

    /// <summary>对准一个站点时放大到这一级。</summary>
    private const double StopFocusZoom = 15.5;

    /// <summary>路线从起点“画”到终点的动画时长，单位秒。</summary>
    private const double RevealSeconds = 0.8;

    /// <summary>鼠标离站点圆点多少像素以内算点中了它。</summary>
    private const double HitRadius = 10;

    /// <summary>世界坐标的原点：南京市中心。坐标取相对于它的差值，数值小，画图时精度高。</summary>
    private static readonly Point Origin = Mercator(32.06, 118.78);

    private static readonly IBrush BackgroundBrush = new SolidColorBrush(Color.Parse("#0B1020"));
    private static readonly IBrush NetworkBrush = new SolidColorBrush(Color.Parse("#B34C6FB5"));
    private static readonly IBrush DimNetworkBrush = new SolidColorBrush(Color.Parse("#593A5488"));
    private static readonly IBrush StopBrush = new SolidColorBrush(Color.Parse("#8FA6DD"));
    private static readonly IBrush LabelBrush = new SolidColorBrush(Color.Parse("#C5CEE0"));
    private static readonly IBrush LabelBackBrush = new SolidColorBrush(Color.Parse("#CC0B1020"));
    private static readonly IBrush OutlineBrush = new SolidColorBrush(Color.Parse("#0B1020"));
    private static readonly Typeface LabelTypeface = new Typeface(FontFamily.Default);
    private static readonly Cursor HandCursor = new Cursor(StandardCursorType.Hand);

    /// <summary>底图。</summary>
    private readonly TileLayer _tiles;

    /// <summary>所有线路合成的一个图形（世界坐标）。数据不变它就不变，只建一次。</summary>
    private StreamGeometry? _network;

    /// <summary>每个有位置的站点的世界坐标，按站点编号查。</summary>
    private Dictionary<int, Point> _stopPositions = new Dictionary<int, Point>();

    /// <summary>
    /// 要突出显示的几条折线（世界坐标）：方案的每一段乘车、选中的线路，或者经过选中站点的各条线路。
    /// 突出显示的内容一换就重新算。
    /// </summary>
    private List<List<Point>> _shapes = new List<List<Point>>();

    /// <summary>和 <see cref="_shapes"/> 一一对应：每条折线的颜色。</summary>
    private List<Color> _shapeColors = new List<Color>();

    /// <summary>所有折线加起来的长度（世界坐标），“画线”动画按它算画到了哪里。</summary>
    private double _shapesLength;

    /// <summary>突出显示的内容涉及的站点编号。这些站点在任何缩放级别下都可以点。</summary>
    private HashSet<int> _highlightStops = new HashSet<int>();

    /// <summary>计时用的秒表，动画按它算进行到了哪里。</summary>
    private readonly Stopwatch _clock = Stopwatch.StartNew();

    /// <summary>正在进行的视野移动动画；没有时为 null。</summary>
    private Flight? _flight;

    /// <summary>“画线”动画是否在等视野移动结束。视野到位后才开始画线。</summary>
    private bool _revealPending;

    /// <summary>“画线”动画开始的时刻（秒表上的秒数）。初始值是很久以前，表示动画早就结束了。</summary>
    private double _revealStart = -1000;

    /// <summary>是否已经向框架申请了下一帧，避免重复申请。</summary>
    private bool _frameRequested;

    /// <summary>比例：世界坐标的 1 个单位（整个世界的宽度）对应多少像素。</summary>
    private double _scale = 1;

    /// <summary>偏移：世界坐标原点画在屏幕上的位置。</summary>
    private Point _offset;

    /// <summary>是否已经设置过初始视野。要等控件有了大小才能设置。</summary>
    private bool _viewReady;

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
            PanelAreaProperty,
            SettingsAreaProperty,
            SettingsProperty);
    }

    /// <summary>
    /// 创建地图控件。
    /// </summary>
    public MapView()
    {
        // 画到控件范围外面的部分裁掉。
        ClipToBounds = true;

        // 底图的瓦片是在后台取的，取到一张就重画一次。
        _tiles = new TileLayer(InvalidateVisual);
    }

    /// <summary>公交服务。</summary>
    public TransitService? Service
    {
        get { return GetValue(ServiceProperty); }
        set { SetValue(ServiceProperty, value); }
    }

    /// <summary>要高亮显示的方案。</summary>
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
    public Stop? FocusStop
    {
        get { return GetValue(FocusStopProperty); }
        set { SetValue(FocusStopProperty, value); }
    }

    /// <summary>用户在地图上点了一个站点时触发，参数是站点编号。</summary>
    public event Action<int>? StopClicked;

    /// <summary>浮在地图上的查询面板占的区域。</summary>
    public Rect PanelArea
    {
        get { return GetValue(PanelAreaProperty); }
        set { SetValue(PanelAreaProperty, value); }
    }

    /// <summary>右上角显示设置面板占的区域。</summary>
    public Rect SettingsArea
    {
        get { return GetValue(SettingsAreaProperty); }
        set { SetValue(SettingsAreaProperty, value); }
    }

    /// <summary>显示设置。</summary>
    public MapSettings Settings
    {
        get { return GetValue(SettingsProperty); }
        set { SetValue(SettingsProperty, value); }
    }

    /// <summary>当前的缩放级别，由比例换算而来：每大 1 级，画面放大一倍。</summary>
    private double Zoom
    {
        get { return Math.Log2(_scale / TileLayer.TileSize); }
    }

    // ------------------------------------------------------------ 坐标换算

    /// <summary>
    /// 墨卡托投影：把地球表面的经纬度摊平成一个正方形，整个世界是 0 到 1，x 向东，y 向南。
    /// 网上的地图都用这种投影，我们用同一种，线路才能和底图对上。
    /// </summary>
    /// <param name="latitude">纬度（WGS-84）。</param>
    /// <param name="longitude">经度（WGS-84）。</param>
    /// <returns>0 到 1 之间的平面坐标。</returns>
    private static Point Mercator(double latitude, double longitude)
    {
        double radians = latitude * Math.PI / 180;
        double x = (longitude + 180) / 360;
        double y = (1 - Math.Log(Math.Tan(radians) + 1 / Math.Cos(radians)) / Math.PI) / 2;
        return new Point(x, y);
    }

    /// <summary>
    /// 第一步换算：数据里的经纬度 → 世界坐标。
    /// 数据来自高德，是 GCJ-02 坐标，先转成底图用的 WGS-84，再做墨卡托投影，最后减去原点。
    /// </summary>
    /// <param name="latitude">纬度（GCJ-02）。</param>
    /// <param name="longitude">经度（GCJ-02）。</param>
    /// <returns>世界坐标。</returns>
    private static Point Project(double latitude, double longitude)
    {
        GeoPoint wgs = CoordinateConverter.GcjToWgs(new GeoPoint(latitude, longitude));
        return Mercator(wgs.Latitude, wgs.Longitude) - Origin;
    }

    /// <summary>
    /// 第二步换算：世界坐标 → 屏幕像素。
    /// </summary>
    /// <param name="world">世界坐标。</param>
    /// <returns>屏幕上的位置。</returns>
    private Point ToScreen(Point world)
    {
        return new Point(world.X * _scale + _offset.X, world.Y * _scale + _offset.Y);
    }

    // ------------------------------------------------------------ 数据和视野

    /// <summary>
    /// 属性变化时由框架调用：数据换了就重建线网图形；要突出显示的内容换了就重新算它的形状，并把视野移过去。
    /// </summary>
    /// <param name="change">哪个属性变了。</param>
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == ServiceProperty)
        {
            BuildNetwork();
            RebuildHighlight();
        }
        else if (change.Property == SettingsProperty)
        {
            // 设置里任何一个值变了都重画。先取消对旧设置的订阅，再订阅新的。
            if (change.OldValue is MapSettings oldSettings)
            {
                oldSettings.PropertyChanged -= OnSettingsChanged;
            }

            Settings.PropertyChanged += OnSettingsChanged;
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
    private void OnSettingsChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        InvalidateVisual();
    }

    /// <summary>
    /// 重新算出要突出显示的折线，并让视野飞过去。
    /// 三种内容同时只显示一种，优先顺序是：方案、线路、站点。
    /// </summary>
    private void RebuildHighlight()
    {
        _shapes = new List<List<Point>>();
        _shapeColors = new List<Color>();
        _highlightStops = new HashSet<int>();
        _shapesLength = 0;

        if (Plan != null)
        {
            // 方案：每一段乘车一条折线，颜色依次取。
            List<RideSegment> segments = Plan.Itinerary.Segments;
            for (int i = 0; i < segments.Count; i++)
            {
                _shapes.Add(SegmentShape(segments[i]));
                _shapeColors.Add(PlanViewModel.SegmentColors[i % PlanViewModel.SegmentColors.Length]);
                _highlightStops.UnionWith(segments[i].StopIds);
            }
        }
        else if (FocusLine != null)
        {
            // 线路：整条线一条折线。
            _shapes.Add(LineShape(FocusLine));
            _shapeColors.Add(PlanViewModel.SegmentColors[0]);
            _highlightStops.UnionWith(FocusLine.StopIds);
        }
        else if (FocusStop != null && Service != null)
        {
            // 站点：经过它的每条线路各一条折线。
            foreach (Line line in Service.Lines)
            {
                if (Array.IndexOf(line.StopIds, FocusStop.Id) >= 0)
                {
                    _shapes.Add(LineShape(line));
                    _shapeColors.Add(PlanViewModel.SegmentColors[0]);
                }
            }

            _highlightStops.Add(FocusStop.Id);
        }

        foreach (List<Point> shape in _shapes)
        {
            for (int k = 1; k < shape.Count; k++)
            {
                _shapesLength += Distance(shape[k - 1], shape[k]);
            }
        }

        // 视野飞过去，到位以后再开始“画线”动画。
        _revealPending = true;
        if (Plan != null || FocusLine != null)
        {
            FlyToShapes();
        }
        else if (FocusStop != null && _stopPositions.TryGetValue(FocusStop.Id, out Point position))
        {
            FlyToPoint(position, Math.Max(Zoom, StopFocusZoom));
        }

        RequestFrame();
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

    /// <summary>
    /// 算出每个站点的世界坐标，并把所有线路合成一个图形。
    /// 用的是世界坐标，和缩放、拖动无关，所以只需要在数据变化时做一次。
    /// </summary>
    private void BuildNetwork()
    {
        _network = null;
        _stopPositions = new Dictionary<int, Point>();
        if (Service == null)
        {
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

        StreamGeometry geometry = new StreamGeometry();
        using (StreamGeometryContext pen = geometry.Open())
        {
            foreach (Line line in Service.Lines)
            {
                List<Point> points = LineShape(line);
                if (points.Count < 2)
                {
                    continue;
                }

                pen.BeginFigure(points[0], false);
                for (int i = 1; i < points.Count; i++)
                {
                    pen.LineTo(points[i]);
                }

                pen.EndFigure(false);
            }
        }

        _network = geometry;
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
    /// <returns>这一段沿路的一串点；线路没有形状时退回到把这一段的站点直接连起来。</returns>
    private List<Point> SegmentShape(RideSegment segment)
    {
        // 退路：这一段经过的站点直接连起来。
        List<Point> stopPoints = new List<Point>();
        foreach (int stopId in segment.StopIds)
        {
            if (_stopPositions.TryGetValue(stopId, out Point position))
            {
                stopPoints.Add(position);
            }
        }

        Line line = segment.Line;
        int boardIndex = FindSegmentStart(line.StopIds, segment.StopIds);
        if (line.Path.Length < 2 || boardIndex < 0)
        {
            return stopPoints;
        }

        List<Point> path = LineShape(line);
        int alightIndex = boardIndex + segment.StopIds.Count - 1;

        // 依次给第 0 站到下车站在形状上定位。fromPiece 是上一个站落在形状的第几小段上。
        int fromPiece = 0;
        int boardPiece = 0;
        Point boardPoint = default;
        Point alightPoint = default;
        for (int i = 0; i <= alightIndex; i++)
        {
            if (!_stopPositions.TryGetValue(line.StopIds[i], out Point stop))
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
    /// 设置刚打开时的视野：原点（南京市中心）在控件正中，能看到主城。
    /// </summary>
    private void ResetView()
    {
        _scale = TileLayer.TileSize * Math.Pow(2, InitialZoom);
        _offset = new Point(Bounds.Width / 2, Bounds.Height / 2);
    }

    /// <summary>
    /// 地图上没被查询面板挡住、适合放路线的那块区域。
    /// 左边让开查询面板；站名写在圆点右边，所以右边也多留一些。
    /// </summary>
    /// <returns>屏幕上的一块矩形。</returns>
    private Rect UsableArea()
    {
        const double padding = 70;
        const double rightPadding = 220;
        double left = PanelArea.Right + padding;
        double width = Math.Max(Bounds.Width - left - rightPadding, 100);
        double height = Math.Max(Bounds.Height - 2 * padding, 100);
        return new Rect(left, (Bounds.Height - height) / 2, width, height);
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
        foreach (List<Point> shape in _shapes)
        {
            foreach (Point point in shape)
            {
                minX = Math.Min(minX, point.X);
                maxX = Math.Max(maxX, point.X);
                minY = Math.Min(minY, point.Y);
                maxY = Math.Max(maxY, point.Y);
            }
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
        double maxScale = TileLayer.TileSize * Math.Pow(2, MaxFitZoom);
        double scale = Math.Min(Math.Min(area.Width / width, area.Height / height), maxScale);

        FlyTo(new Point((minX + maxX) / 2, (minY + maxY) / 2), scale);
    }

    /// <summary>
    /// 让视野飞到“某个地点在可用区域正中、缩放到指定级别”的位置。
    /// </summary>
    /// <param name="world">地点的世界坐标。</param>
    /// <param name="zoom">缩放级别。</param>
    private void FlyToPoint(Point world, double zoom)
    {
        FlyTo(world, TileLayer.TileSize * Math.Pow(2, Math.Min(zoom, MaxZoom)));
    }

    /// <summary>
    /// 开始一段视野移动的动画：结束时，世界坐标 <paramref name="world"/> 落在可用区域的正中，比例是 <paramref name="scale"/>。
    /// <para>
    /// 动画的做法参考导航软件：两个地方离得远时，先拉远、平移、再拉近，像镜头飞过去一样。
    /// 这里只记下起点、终点和要拉远多少，每一帧的位置由 <see cref="AdvanceFlight"/> 算。
    /// </para>
    /// </summary>
    /// <param name="world">目标地点的世界坐标。</param>
    /// <param name="scale">目标比例。</param>
    private void FlyTo(Point world, double scale)
    {
        if (Bounds.Width <= 0 || Bounds.Height <= 0)
        {
            return;
        }

        Rect area = UsableArea();
        Point anchor = area.Center;
        _viewReady = true;

        // 现在落在可用区域正中的是世界上的哪个点：由 屏幕 = 世界 × 比例 + 偏移 反过来算。
        Point startWorld = new Point((anchor.X - _offset.X) / _scale, (anchor.Y - _offset.Y) / _scale);

        // 缩放用“级别”（比例的以 2 为底的对数）来插值，每一级看起来变化一样大。
        double startLevel = Math.Log2(_scale);
        double endLevel = Math.Log2(scale);

        // 两地在屏幕上相距多远（按两个比例里较小的那个算）。超过一屏就需要先拉远：
        // 每拉远一级，屏幕上的距离减半，所以要拉远 log2(距离 ÷ 一屏) 级。
        double pixels = Distance(startWorld, world) * Math.Min(_scale, scale);
        double screenful = Math.Min(area.Width, area.Height);
        double dip = pixels > screenful ? Math.Min(Math.Log2(pixels / screenful), 5) : 0;

        if (!Settings.Animate || TopLevel.GetTopLevel(this) == null || (pixels < 2 && Math.Abs(endLevel - startLevel) < 0.01))
        {
            // 控件还没显示出来，或者本来就在目标位置：直接到位，不做动画。
            _scale = scale;
            _offset = new Point(anchor.X - world.X * scale, anchor.Y - world.Y * scale);
            _flight = null;
            InvalidateVisual();
            return;
        }

        // 缩放变化越大、拉远得越多，动画越长，但有上下限。
        double duration = Math.Clamp(0.45 + 0.18 * Math.Abs(endLevel - startLevel) + 0.3 * dip, 0.45, 1.8);
        _flight = new Flight(_clock.Elapsed.TotalSeconds, duration, anchor, startWorld, world, startLevel, endLevel, dip);
        RequestFrame();
    }

    /// <summary>
    /// 把视野移动的动画推进到当前时刻：算出此刻的比例和偏移。
    /// </summary>
    /// <param name="now">当前时刻（秒表上的秒数）。</param>
    private void AdvanceFlight(double now)
    {
        Flight flight = _flight!;
        double t = (now - flight.StartTime) / flight.Duration;
        if (t >= 1)
        {
            t = 1;
            _flight = null;
        }

        double progress = EaseInOut(t);
        double level = flight.LevelAt(progress);
        double travel = flight.TravelAt(progress);

        _scale = Math.Pow(2, level);
        double worldX = flight.StartWorld.X + (flight.EndWorld.X - flight.StartWorld.X) * travel;
        double worldY = flight.StartWorld.Y + (flight.EndWorld.Y - flight.StartWorld.Y) * travel;

        // 让这个世界坐标落在可用区域的正中。
        _offset = new Point(flight.Anchor.X - worldX * _scale, flight.Anchor.Y - worldY * _scale);
    }

    /// <summary>
    /// 缓动：把匀速的 0 到 1 变成“慢 – 快 – 慢”的 0 到 1，动画起步和停下都更柔和。
    /// </summary>
    /// <param name="t">匀速的进度，0 到 1。</param>
    /// <returns>缓动后的进度，0 到 1。</returns>
    private static double EaseInOut(double t)
    {
        return t < 0.5 ? 4 * t * t * t : 1 - Math.Pow(-2 * t + 2, 3) / 2;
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

        double t = Math.Clamp((_clock.Elapsed.TotalSeconds - _revealStart) / RevealSeconds, 0, 1);
        return EaseInOut(t);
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
            return;
        }

        _frameRequested = true;
        window.RequestAnimationFrame(OnFrame);
    }

    /// <summary>
    /// 每一帧调用一次：推进动画、重画；动画还没结束就接着申请下一帧。
    /// </summary>
    /// <param name="time">框架给的时间，这里用自己的秒表，用不到它。</param>
    private void OnFrame(TimeSpan time)
    {
        _frameRequested = false;

        if (_flight != null)
        {
            AdvanceFlight(_clock.Elapsed.TotalSeconds);
        }

        // 视野到位了，开始画线。
        if (_flight == null && _revealPending)
        {
            _revealPending = false;
            _revealStart = _clock.Elapsed.TotalSeconds;
        }

        InvalidateVisual();

        if (_flight != null || RevealProgress() < 1)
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

        // 用户自己动了地图，正在进行的视野动画就停下。
        _flight = null;

        Point cursor = e.GetPosition(this);
        double factor = e.Delta.Y > 0 ? 1.25 : 1 / 1.25;
        double newScale = Math.Clamp(
            _scale * factor,
            TileLayer.TileSize * Math.Pow(2, MinZoom),
            TileLayer.TileSize * Math.Pow(2, MaxZoom));
        factor = newScale / _scale;

        // 要求：鼠标下面的那个地点，缩放前后在屏幕上的位置不变。
        // 屏幕 = 世界 × 比例 + 偏移，比例乘了 factor，解出新的偏移就是下面这个式子。
        _offset = new Point(
            cursor.X - (cursor.X - _offset.X) * factor,
            cursor.Y - (cursor.Y - _offset.Y) * factor);
        _scale = newScale;

        InvalidateVisual();
        e.Handled = true;
    }

    /// <summary>
    /// 按下鼠标：开始拖动，记下起点。
    /// </summary>
    /// <param name="e">鼠标事件。</param>
    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        _flight = null;
        _dragStart = e.GetPosition(this);
        _offsetAtDragStart = _offset;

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
            _offset = _offsetAtDragStart + (e.GetPosition(this) - start);
            InvalidateVisual();
        }
        else
        {
            Cursor = HitStop(e.GetPosition(this)) >= 0 ? HandCursor : null;
        }
    }

    /// <summary>
    /// 松开鼠标：结束拖动。如果从按下到松开几乎没移动，就算一次点击，点中了站点就通知外面。
    /// </summary>
    /// <param name="e">鼠标事件。</param>
    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);

        Point cursor = e.GetPosition(this);
        bool isClick = _dragStart is Point start && Distance(start, cursor) < 4;
        _dragStart = null;
        e.Pointer.Capture(null);

        if (isClick)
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
        bool allStops = Settings.ShowStops && Zoom >= ShowStopsZoom;
        int best = -1;
        double bestDistance = HitRadius;
        foreach (KeyValuePair<int, Point> entry in _stopPositions)
        {
            if (!allStops && !_highlightStops.Contains(entry.Key))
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
            ResetView();
            _viewReady = true;
        }

        // 背景。画了背景，整个控件范围才能收到鼠标事件；底图还没取到的地方也露出它。
        context.FillRectangle(BackgroundBrush, new Rect(Bounds.Size));

        // 底图。它要的是“画面左上角对应世界的哪里”：由 屏幕 = 世界 × 比例 + 偏移 反过来算，再加回原点。
        Point topLeft = new Point(-_offset.X / _scale, -_offset.Y / _scale) + Origin;
        if (Settings.ShowTiles)
        {
            _tiles.Draw(context, Bounds.Size, _scale, topLeft);

            // 调暗底图：在它上面盖一层半透明的背景色，亮度越低盖得越实。
            if (Settings.TileBrightness < 1)
            {
                using (context.PushOpacity(1 - Settings.TileBrightness))
                {
                    context.FillRectangle(BackgroundBrush, new Rect(Bounds.Size));
                }
            }
        }

        DrawNetwork(context);
        DrawStops(context);

        double reveal = RevealProgress();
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
            DrawFocusStop(context, FocusStop, reveal);
        }

        // 最后把两块面板后面的画面模糊掉，做出毛玻璃的效果。
        if (PanelArea.Width > 0)
        {
            context.Custom(new GlassEffect(new Rect(Bounds.Size), PanelArea, (float)Settings.GlassBlur));
        }

        if (SettingsArea.Width > 0)
        {
            context.Custom(new GlassEffect(new Rect(Bounds.Size), SettingsArea, (float)Settings.GlassBlur));
        }
    }

    /// <summary>
    /// 画全部线路。线网图形是用世界坐标建的，这里让画图工具替我们做“乘比例、加偏移”，
    /// 不用自己把十几万个点逐个换算。
    /// </summary>
    /// <param name="context">画图工具。</param>
    private void DrawNetwork(DrawingContext context)
    {
        if (_network == null || Settings.NetworkOpacity <= 0)
        {
            return;
        }

        // 有突出显示的内容时把线网画暗一些。
        IBrush brush = _shapes.Count == 0 ? NetworkBrush : DimNetworkBrush;

        // 变换会把线宽也一起放大，所以线宽先除以比例，放大后正好是 1.2 像素。
        Pen pen = new Pen(brush, 1.2 / _scale);
        Matrix transform = Matrix.CreateScale(_scale, _scale) * Matrix.CreateTranslation(_offset.X, _offset.Y);
        using (context.PushOpacity(Settings.NetworkOpacity))
        using (context.PushTransform(transform))
        {
            context.DrawGeometry(null, pen, _network);
        }
    }

    /// <summary>
    /// 画站点。开关关着时不画；看全城时不画；放大到一定程度画圆点；再放大就加上站名。
    /// </summary>
    /// <param name="context">画图工具。</param>
    private void DrawStops(DrawingContext context)
    {
        if (Service == null || !Settings.ShowStops || Zoom < ShowStopsZoom)
        {
            return;
        }

        // 只处理落在屏幕里的站点。
        List<Stop> visible = new List<Stop>();
        Rect screen = new Rect(Bounds.Size);
        foreach (Stop stop in Service.Stops)
        {
            if (_stopPositions.TryGetValue(stop.Id, out Point position) && screen.Contains(ToScreen(position)))
            {
                visible.Add(stop);
            }
        }

        foreach (Stop stop in visible)
        {
            context.DrawEllipse(StopBrush, null, ToScreen(_stopPositions[stop.Id]), 2.5, 2.5);
        }

        if (!Settings.ShowStopNames || Zoom < ShowStopNamesZoom)
        {
            return;
        }

        // 站名一个一个写，会和已经写了的站名重叠的就不写。
        // 这样站点稀的地方每个都有名字，密的地方显示其中一部分，再放大就都出来了。
        List<Rect> usedAreas = new List<Rect>();
        foreach (Stop stop in visible)
        {
            DrawLabel(context, stop.Name, ToScreen(_stopPositions[stop.Id]), LabelBrush, 11, usedAreas, true);
        }
    }

    /// <summary>
    /// 画突出显示的折线。reveal 小于 1 时只画前面的一部分，一帧比一帧多，看起来就是线从起点画向终点。
    /// </summary>
    /// <param name="context">画图工具。</param>
    /// <param name="reveal">画到了全长的几分之几，0 到 1。</param>
    /// <param name="width">线宽，像素。</param>
    /// <param name="opacity">线的不透明度，0 到 1。</param>
    private void DrawShapes(DrawingContext context, double reveal, double width, double opacity)
    {
        // budget 是还能画多长（世界坐标），每画一小段就扣掉这一小段的长度，扣完为止。
        double budget = _shapesLength * reveal;
        bool partial = reveal < 1;

        for (int i = 0; i < _shapes.Count; i++)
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

            // 先画一条更粗的深色线垫底，彩色线和下面的线网就分得开。
            Pen outline = new Pen(OutlineBrush, width + 3.5, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
            Pen line = new Pen(
                new SolidColorBrush(_shapeColors[i], opacity), width, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
            context.DrawGeometry(null, outline, geometry);
            context.DrawGeometry(null, line, geometry);

            if (partial && budget <= 0)
            {
                break;
            }
        }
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
        // 第一遍：线。
        DrawShapes(context, reveal, Settings.RouteWidth, 1);

        // 第二遍：途经站的小圆点。放在线的后面画，圆点才不会被别的段的线盖住。
        foreach (RideSegment segment in plan.Segments)
        {
            for (int k = 1; k < segment.StopIds.Count - 1; k++)
            {
                if (_stopPositions.TryGetValue(segment.StopIds[k], out Point position))
                {
                    context.DrawEllipse(OutlineBrush, null, ToScreen(position), 3, 3);
                    context.DrawEllipse(Brushes.White, null, ToScreen(position), 1.8, 1.8);
                }
            }
        }

        // 第三遍：上车、换乘、下车的站，大圆点加站名。
        // usedAreas 记下已经写了字的位置，后面的站名和它们重叠时往下挪。
        List<Rect> usedAreas = new List<Rect>();
        for (int i = 0; i < plan.Segments.Count; i++)
        {
            RideSegment segment = plan.Segments[i];
            Color color = PlanViewModel.SegmentColors[i % PlanViewModel.SegmentColors.Length];
            DrawKeyStop(context, segment.StopIds[0], color, i == 0 ? "起 " : "换乘 ", usedAreas);

            if (i == plan.Segments.Count - 1)
            {
                DrawKeyStop(context, segment.StopIds[segment.StopIds.Count - 1], color, "终 ", usedAreas);
            }
        }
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
        DrawShapes(context, reveal, Settings.RouteWidth, 1);

        int last = line.StopIds.Length - 1;
        for (int k = 1; k < last; k++)
        {
            if (_stopPositions.TryGetValue(line.StopIds[k], out Point position))
            {
                context.DrawEllipse(OutlineBrush, null, ToScreen(position), 3.5, 3.5);
                context.DrawEllipse(Brushes.White, null, ToScreen(position), 2.2, 2.2);
            }
        }

        // 先写起点和终点，它们优先占位置；再写中间的站名。
        List<Rect> usedAreas = new List<Rect>();
        Color color = PlanViewModel.SegmentColors[0];
        DrawKeyStop(context, line.StopIds[0], color, "起 ", usedAreas);
        DrawKeyStop(context, line.StopIds[last], color, "终 ", usedAreas);

        for (int k = 1; k < last && Service != null; k++)
        {
            if (_stopPositions.TryGetValue(line.StopIds[k], out Point position))
            {
                DrawLabel(
                    context, Service.GetStopName(line.StopIds[k]), ToScreen(position), LabelBrush, 11, usedAreas, true);
            }
        }
    }

    /// <summary>
    /// 画选中的站点：经过它的线路画成半透明的细线，站点本身画一个大圆点加站名，
    /// 刚对准时有一圈向外扩散的光环。
    /// </summary>
    /// <param name="context">画图工具。</param>
    /// <param name="stop">站点。</param>
    /// <param name="reveal">动画的进度，这里用来画光环。</param>
    private void DrawFocusStop(DrawingContext context, Stop stop, double reveal)
    {
        DrawShapes(context, 1, Settings.RouteWidth * 0.55, 0.75);

        if (!_stopPositions.TryGetValue(stop.Id, out Point position))
        {
            return;
        }

        Point center = ToScreen(position);
        Color color = PlanViewModel.SegmentColors[0];
        if (reveal < 1)
        {
            // 光环：半径越来越大，同时越来越淡。
            Pen ring = new Pen(new SolidColorBrush(color, 1 - reveal), 2.5);
            context.DrawEllipse(null, ring, center, 8 + 30 * reveal, 8 + 30 * reveal);
        }

        context.DrawEllipse(Brushes.White, new Pen(new SolidColorBrush(color), 3.5), center, 7, 7);
        DrawLabel(context, stop.Name, center, Brushes.White, 14);
    }

    /// <summary>
    /// 画方案里的一个关键站点（上车、换乘或下车）：白底彩边的大圆点，旁边写站名。
    /// </summary>
    /// <param name="context">画图工具。</param>
    /// <param name="stopId">站点编号。</param>
    /// <param name="color">圆点边框的颜色。</param>
    /// <param name="prefix">写在站名前面的字：“起”“换乘”“终”。</param>
    /// <param name="usedAreas">已经写了字的位置，用来避开重叠。</param>
    private void DrawKeyStop(DrawingContext context, int stopId, Color color, string prefix, List<Rect> usedAreas)
    {
        if (Service == null || !_stopPositions.TryGetValue(stopId, out Point position))
        {
            return;
        }

        Point center = ToScreen(position);
        context.DrawEllipse(Brushes.White, new Pen(new SolidColorBrush(color), 3), center, 6, 6);
        DrawLabel(context, prefix + Service.GetStopName(stopId), center, Brushes.White, 13, usedAreas);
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
    /// 一段视野移动的动画需要记住的东西：从哪到哪、多长时间、中途拉远多少。
    /// </summary>
    private sealed class Flight
    {
        /// <summary>把整段动画分成多少小份来算“走了多远”。</summary>
        private const int Steps = 64;

        /// <summary>进度每到一小份的末尾时，已经走完全程的几分之几。</summary>
        private readonly double[] _travel = new double[Steps + 1];

        /// <summary>
        /// 创建一段视野移动的动画。
        /// </summary>
        /// <param name="startTime">开始的时刻（秒）。</param>
        /// <param name="duration">时长（秒）。</param>
        /// <param name="anchor">屏幕上的固定点（可用区域的正中）。</param>
        /// <param name="startWorld">开始时落在固定点上的世界坐标。</param>
        /// <param name="endWorld">结束时落在固定点上的世界坐标。</param>
        /// <param name="startLevel">开始时的缩放（比例的以 2 为底的对数）。</param>
        /// <param name="endLevel">结束时的缩放。</param>
        /// <param name="dip">中途额外拉远多少级。</param>
        public Flight(
            double startTime,
            double duration,
            Point anchor,
            Point startWorld,
            Point endWorld,
            double startLevel,
            double endLevel,
            double dip)
        {
            StartTime = startTime;
            Duration = duration;
            Anchor = anchor;
            StartWorld = startWorld;
            EndWorld = endWorld;
            StartLevel = startLevel;
            EndLevel = endLevel;
            Dip = dip;

            // 要让画面看起来匀速移动：比例大（放得很大）的时候，世界坐标每一步只能走一点点；
            // 比例小（拉远了）的时候可以走一大步。所以每一小份走的距离和“1 ÷ 比例”成正比。
            // 先把每一小份的“1 ÷ 比例”累加起来，最后都除以总和，得到“走完了几分之几”。
            for (int i = 1; i <= Steps; i++)
            {
                double middle = (i - 0.5) / Steps;
                _travel[i] = _travel[i - 1] + Math.Pow(2, -LevelAt(middle));
            }

            for (int i = 1; i <= Steps; i++)
            {
                _travel[i] /= _travel[Steps];
            }
        }

        /// <summary>开始的时刻（秒）。</summary>
        public double StartTime { get; }

        /// <summary>时长（秒）。</summary>
        public double Duration { get; }

        /// <summary>屏幕上的固定点。</summary>
        public Point Anchor { get; }

        /// <summary>开始时落在固定点上的世界坐标。</summary>
        public Point StartWorld { get; }

        /// <summary>结束时落在固定点上的世界坐标。</summary>
        public Point EndWorld { get; }

        /// <summary>开始时的缩放。</summary>
        public double StartLevel { get; }

        /// <summary>结束时的缩放。</summary>
        public double EndLevel { get; }

        /// <summary>中途额外拉远多少级。</summary>
        public double Dip { get; }

        /// <summary>
        /// 进度为 progress 时的缩放：从开始的级别均匀变到结束的级别，
        /// 再减去一个“中间最大、两头为零”的量（正弦曲线的前半个周期），就是中途拉远的效果。
        /// </summary>
        /// <param name="progress">进度，0 到 1。</param>
        /// <returns>缩放（比例的以 2 为底的对数）。</returns>
        public double LevelAt(double progress)
        {
            return StartLevel + (EndLevel - StartLevel) * progress - Dip * Math.Sin(Math.PI * progress);
        }

        /// <summary>
        /// 进度为 progress 时已经走完全程的几分之几：在预先算好的表里查，两格之间按比例取。
        /// </summary>
        /// <param name="progress">进度，0 到 1。</param>
        /// <returns>0 到 1。</returns>
        public double TravelAt(double progress)
        {
            double position = Math.Clamp(progress, 0, 1) * Steps;
            int index = Math.Min((int)position, Steps - 1);
            return _travel[index] + (_travel[index + 1] - _travel[index]) * (position - index);
        }
    }

    /// <summary>
    /// 毛玻璃效果：把已经画好的画面里指定的一块圆角矩形区域模糊掉。
    /// Avalonia 自带的画图工具做不了“模糊已经画好的内容”，所以这里直接用它底层的 Skia 画图库。
    /// </summary>
    private sealed class GlassEffect : ICustomDrawOperation
    {
        /// <summary>要模糊的区域。</summary>
        private readonly Rect _area;

        /// <summary>模糊程度。</summary>
        private readonly float _blur;

        /// <summary>
        /// 创建一次毛玻璃绘制。
        /// </summary>
        /// <param name="bounds">整个地图控件的范围。</param>
        /// <param name="area">要模糊的区域。</param>
        /// <param name="blur">模糊程度，数值越大越模糊，0 是不模糊。</param>
        public GlassEffect(Rect bounds, Rect area, float blur)
        {
            Bounds = bounds;
            _area = area;
            _blur = blur;
        }

        /// <summary>这次绘制影响的范围。</summary>
        public Rect Bounds { get; }

        /// <summary>
        /// 这块效果不接收鼠标事件。
        /// </summary>
        /// <param name="p">鼠标位置。</param>
        /// <returns>总是返回 false。</returns>
        public bool HitTest(Point p)
        {
            return false;
        }

        /// <summary>
        /// 判断和另一次绘制是否完全相同。相同的话框架可以跳过重画。
        /// 这里总是回答“不同”：毛玻璃后面的地图随时在变，每次都要重新模糊。
        /// </summary>
        /// <param name="other">另一次绘制。</param>
        /// <returns>总是返回 false。</returns>
        public bool Equals(ICustomDrawOperation? other)
        {
            return false;
        }

        /// <summary>
        /// 没有需要释放的资源。
        /// </summary>
        public void Dispose()
        {
        }

        /// <summary>
        /// 执行绘制。
        /// </summary>
        /// <param name="context">底层画图工具。</param>
        public void Render(ImmediateDrawingContext context)
        {
            ISkiaSharpApiLeaseFeature? feature = context.TryGetFeature<ISkiaSharpApiLeaseFeature>();
            if (feature == null || _blur <= 0)
            {
                // 没有用 Skia 画图（极少见），或者设置里把模糊关了：不做模糊，面板本身的半透明底色仍然在。
                return;
            }

            using ISkiaSharpApiLease lease = feature.Lease();
            SKCanvas canvas = lease.SkCanvas;

            SKRect rect = new SKRect((float)_area.Left, (float)_area.Top, (float)_area.Right, (float)_area.Bottom);
            using SKRoundRect shape = new SKRoundRect(rect, PanelCornerRadius, PanelCornerRadius);

            // 两步处理：先模糊，再把颜色加浓。加浓用的是“颜色矩阵”，
            // 它把每个像素的颜色往远离灰色的方向拉，GlassSaturation 是拉多少倍。
            using SKImageFilter blur = SKImageFilter.CreateBlur(_blur, _blur);
            using SKColorFilter saturate = SKColorFilter.CreateColorMatrix(SaturationMatrix(GlassSaturation));
            using SKImageFilter glass = SKImageFilter.CreateColorFilter(saturate, blur);

            // 先把画图范围限制在面板的圆角矩形里；
            // 再开一个“图层”，让它把范围内已经画好的内容取出来、处理后放回去。
            canvas.Save();
            canvas.ClipRoundRect(shape, SKClipOperation.Intersect, true);
            canvas.SaveLayer(new SKCanvasSaveLayerRec { Backdrop = glass });
            canvas.Restore();
            canvas.Restore();
        }

        /// <summary>
        /// 生成“颜色加浓”的颜色矩阵。矩阵有 4 行 5 列，每一行算出新颜色的一个分量（红、绿、蓝、透明度）。
        /// 0.213、0.715、0.072 是人眼对红、绿、蓝的敏感程度，用它们算出的是这个颜色的“灰度”。
        /// </summary>
        /// <param name="amount">加浓的倍数，1 是不变。</param>
        /// <returns>20 个数，按行排列。</returns>
        private static float[] SaturationMatrix(float amount)
        {
            float r = 0.213f * (1 - amount);
            float g = 0.715f * (1 - amount);
            float b = 0.072f * (1 - amount);
            return new float[]
            {
                r + amount, g, b, 0, 0,
                r, g + amount, b, 0, 0,
                r, g, b + amount, 0, 0,
                0, 0, 0, 1, 0,
            };
        }
    }
}