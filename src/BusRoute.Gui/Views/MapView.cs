using System;
using System.Collections.Generic;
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
/// 选中的乘车方案用粗的彩色线画在最上面。支持滚轮缩放和按住拖动。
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

    /// <summary>浮在地图上的查询面板占的区域。地图在它后面画毛玻璃，对准路线时避开它。</summary>
    public static readonly StyledProperty<Rect> PanelAreaProperty =
        AvaloniaProperty.Register<MapView, Rect>(nameof(PanelArea));

    /// <summary>是否显示站点的圆点和站名。由界面上的开关绑定传进来。</summary>
    public static readonly StyledProperty<bool> ShowStopsProperty =
        AvaloniaProperty.Register<MapView, bool>(nameof(ShowStops), true);

    /// <summary>查询面板的圆角半径，毛玻璃的形状要和它一致。</summary>
    private const float PanelCornerRadius = 16;

    /// <summary>毛玻璃的模糊程度，数值越大越模糊。</summary>
    private const float GlassBlur = 14;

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

    /// <summary>底图。</summary>
    private readonly TileLayer _tiles;

    /// <summary>所有线路合成的一个图形（世界坐标）。数据不变它就不变，只建一次。</summary>
    private StreamGeometry? _network;

    /// <summary>每个有位置的站点的世界坐标，按站点编号查。</summary>
    private Dictionary<int, Point> _stopPositions = new Dictionary<int, Point>();

    /// <summary>选中方案的每一段在世界坐标里的形状（沿着道路的一串点）。方案一换就重新算。</summary>
    private List<List<Point>> _planShapes = new List<List<Point>>();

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
        AffectsRender<MapView>(ServiceProperty, PlanProperty, PanelAreaProperty, ShowStopsProperty);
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

    /// <summary>浮在地图上的查询面板占的区域。</summary>
    public Rect PanelArea
    {
        get { return GetValue(PanelAreaProperty); }
        set { SetValue(PanelAreaProperty, value); }
    }

    /// <summary>是否显示站点的圆点和站名。</summary>
    public bool ShowStops
    {
        get { return GetValue(ShowStopsProperty); }
        set { SetValue(ShowStopsProperty, value); }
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
    /// 属性变化时由框架调用：数据换了就重建线网图形，选中的方案换了就算出它的形状并把视野移过去。
    /// </summary>
    /// <param name="change">哪个属性变了。</param>
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == ServiceProperty)
        {
            BuildNetwork();
        }
        else if (change.Property == PlanProperty)
        {
            _planShapes = new List<List<Point>>();
            if (Plan != null)
            {
                foreach (RideSegment segment in Plan.Itinerary.Segments)
                {
                    _planShapes.Add(SegmentShape(segment));
                }

                FitToPlan();
            }
        }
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
    /// 调整比例和偏移，让选中的方案正好落在控件里没被面板挡住的地方。
    /// </summary>
    private void FitToPlan()
    {
        if (Bounds.Width <= 0 || Bounds.Height <= 0)
        {
            return;
        }

        // 先求出方案所有的点在世界坐标里的范围。
        double minX = double.MaxValue;
        double minY = double.MaxValue;
        double maxX = double.MinValue;
        double maxY = double.MinValue;
        foreach (List<Point> shape in _planShapes)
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
            // 方案里的站点都没有位置。
            return;
        }

        // 路线要放进“可用区域”里：左边让开查询面板；站名写在圆点右边，所以右边也要多留一些。
        const double padding = 70;
        const double rightPadding = 220;
        double left = PanelArea.Right + padding;
        double areaWidth = Math.Max(Bounds.Width - left - rightPadding, 100);
        double areaHeight = Math.Max(Bounds.Height - 2 * padding, 100);

        // 横向和纵向各算一个“刚好放下”的比例，取小的那个，两个方向就都放得下；再限制最多放大到多少。
        double width = Math.Max(maxX - minX, 1e-9);
        double height = Math.Max(maxY - minY, 1e-9);
        double maxScale = TileLayer.TileSize * Math.Pow(2, MaxFitZoom);
        _scale = Math.Min(Math.Min(areaWidth / width, areaHeight / height), maxScale);

        // 让路线范围的中心落在可用区域的中心。
        double centerX = (minX + maxX) / 2;
        double centerY = (minY + maxY) / 2;
        _offset = new Point(
            left + areaWidth / 2 - centerX * _scale,
            Bounds.Height / 2 - centerY * _scale);
        _viewReady = true;
        InvalidateVisual();
    }

    // ------------------------------------------------------------ 鼠标操作

    /// <summary>
    /// 滚轮：以鼠标所在位置为中心放大或缩小。
    /// </summary>
    /// <param name="e">滚轮事件。</param>
    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);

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
        _dragStart = e.GetPosition(this);
        _offsetAtDragStart = _offset;

        // 捕获鼠标：拖出控件范围也能继续收到移动事件。
        e.Pointer.Capture(this);
    }

    /// <summary>
    /// 移动鼠标：正在拖动时，鼠标移动了多少，地图就跟着移动多少。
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
    }

    /// <summary>
    /// 松开鼠标：结束拖动。
    /// </summary>
    /// <param name="e">鼠标事件。</param>
    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        _dragStart = null;
        e.Pointer.Capture(null);
    }

    // ------------------------------------------------------------ 画图

    /// <summary>
    /// 画出整个地图。每次需要刷新时框架都会调用它，从头画一遍。
    /// 后画的盖在先画的上面，所以顺序是：背景 → 底图 → 全部线路 → 站点 → 选中的方案 → 面板后面的毛玻璃。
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
        _tiles.Draw(context, Bounds.Size, _scale, topLeft);

        DrawNetwork(context);
        DrawStops(context);

        if (Plan != null)
        {
            DrawPlan(context, Plan.Itinerary);
        }

        // 最后把查询面板后面的那一块模糊掉，做出毛玻璃的效果。
        if (PanelArea.Width > 0)
        {
            context.Custom(new GlassEffect(new Rect(Bounds.Size), PanelArea));
        }
    }

    /// <summary>
    /// 画全部线路。线网图形是用世界坐标建的，这里让画图工具替我们做“乘比例、加偏移”，
    /// 不用自己把十几万个点逐个换算。
    /// </summary>
    /// <param name="context">画图工具。</param>
    private void DrawNetwork(DrawingContext context)
    {
        if (_network == null)
        {
            return;
        }

        // 有选中的方案时把线网画暗一些，突出方案。
        IBrush brush = Plan == null ? NetworkBrush : DimNetworkBrush;

        // 变换会把线宽也一起放大，所以线宽先除以比例，放大后正好是 1.2 像素。
        Pen pen = new Pen(brush, 1.2 / _scale);
        Matrix transform = Matrix.CreateScale(_scale, _scale) * Matrix.CreateTranslation(_offset.X, _offset.Y);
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
        if (Service == null || !ShowStops || Zoom < ShowStopsZoom)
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

        if (Zoom < ShowStopNamesZoom)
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
    /// 画选中的方案：每一段乘车一种颜色的粗线，途经站画小圆点，
    /// 上车、换乘、下车的站画大圆点并标出站名。
    /// </summary>
    /// <param name="context">画图工具。</param>
    /// <param name="plan">方案。</param>
    private void DrawPlan(DrawingContext context, Itinerary plan)
    {
        // 第一遍：线。先画一条更粗的深色线垫底，彩色线和下面的线网就分得开。
        for (int i = 0; i < _planShapes.Count; i++)
        {
            List<Point> shape = _planShapes[i];
            if (shape.Count < 2)
            {
                continue;
            }

            // 把这一段的形状换成屏幕坐标，连成一条折线。
            StreamGeometry geometry = new StreamGeometry();
            using (StreamGeometryContext pen = geometry.Open())
            {
                pen.BeginFigure(ToScreen(shape[0]), false);
                for (int k = 1; k < shape.Count; k++)
                {
                    pen.LineTo(ToScreen(shape[k]));
                }

                pen.EndFigure(false);
            }

            Color color = PlanViewModel.SegmentColors[i % PlanViewModel.SegmentColors.Length];
            Pen outline = new Pen(OutlineBrush, 8, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
            Pen line = new Pen(new SolidColorBrush(color), 4.5, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
            context.DrawGeometry(null, outline, geometry);
            context.DrawGeometry(null, line, geometry);
        }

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
    /// 毛玻璃效果：把已经画好的画面里指定的一块圆角矩形区域模糊掉。
    /// Avalonia 自带的画图工具做不了“模糊已经画好的内容”，所以这里直接用它底层的 Skia 画图库。
    /// </summary>
    private sealed class GlassEffect : ICustomDrawOperation
    {
        /// <summary>要模糊的区域。</summary>
        private readonly Rect _area;

        /// <summary>
        /// 创建一次毛玻璃绘制。
        /// </summary>
        /// <param name="bounds">整个地图控件的范围。</param>
        /// <param name="area">要模糊的区域。</param>
        public GlassEffect(Rect bounds, Rect area)
        {
            Bounds = bounds;
            _area = area;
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
            if (feature == null)
            {
                // 没有用 Skia 画图（极少见）：不做模糊，面板本身的半透明底色仍然在。
                return;
            }

            using ISkiaSharpApiLease lease = feature.Lease();
            SKCanvas canvas = lease.SkCanvas;

            SKRect rect = new SKRect((float)_area.Left, (float)_area.Top, (float)_area.Right, (float)_area.Bottom);
            using SKRoundRect shape = new SKRoundRect(rect, PanelCornerRadius, PanelCornerRadius);
            using SKImageFilter blur = SKImageFilter.CreateBlur(GlassBlur, GlassBlur);

            // 先把画图范围限制在面板的圆角矩形里；
            // 再开一个“图层”，让它把范围内已经画好的内容取出来、模糊后放回去。
            canvas.Save();
            canvas.ClipRoundRect(shape, SKClipOperation.Intersect, true);
            canvas.SaveLayer(new SKCanvasSaveLayerRec { Backdrop = blur });
            canvas.Restore();
            canvas.Restore();
        }
    }
}