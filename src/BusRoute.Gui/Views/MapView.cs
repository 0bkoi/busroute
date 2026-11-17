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
/// 线网地图：自己画的控件，没有底图。把所有线路按站点的经纬度画成细线，
/// 选中的乘车方案用粗的彩色线画在上面。支持滚轮缩放和按住拖动。
/// <para>
/// 整个控件只有两步换算：
/// 经纬度 → 平面坐标（<see cref="ToWorld"/>，固定不变），
/// 平面坐标 → 屏幕像素（乘以 <see cref="_scale"/> 再加 <see cref="_offset"/>）。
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

    /// <summary>查询面板的圆角半径，毛玻璃的形状要和它一致。</summary>
    private const float PanelCornerRadius = 16;

    /// <summary>毛玻璃的模糊程度，数值越大越模糊。</summary>
    private const float GlassBlur = 14;

    /// <summary>平面坐标的原点（南京市中心附近）。坐标取相对于它的差值，数值小，画图时精度高。</summary>
    private const double OriginLongitude = 118.78;

    /// <summary>平面坐标原点的纬度。</summary>
    private const double OriginLatitude = 32.06;

    /// <summary>
    /// 经度方向的压缩系数。同样是 1 度，经度方向的实际距离比纬度方向短，
    /// 在南京的纬度上约是 cos(32°) ≈ 0.85 倍。不乘这个系数，地图会被横向拉宽。
    /// </summary>
    private static readonly double LongitudeFactor = Math.Cos(OriginLatitude * Math.PI / 180);

    /// <summary>刚打开时，窗口高度对应多少度纬度（0.3 度约 33 公里，正好看到主城）。</summary>
    private const double InitialLatitudeSpan = 0.3;

    /// <summary>比例小于这个值时不画站点圆点（看全城时站点太密）。单位：像素/度。</summary>
    private const double ShowStopsScale = 9000;

    /// <summary>屏幕里的站点不超过这个数时才显示站名，否则文字会叠在一起。</summary>
    private const int MaxLabeledStops = 60;

    private static readonly IBrush BackgroundBrush = new SolidColorBrush(Color.Parse("#0B1020"));
    private static readonly IBrush NetworkBrush = new SolidColorBrush(Color.Parse("#2F3D63"));
    private static readonly IBrush DimNetworkBrush = new SolidColorBrush(Color.Parse("#1B2440"));
    private static readonly IBrush StopBrush = new SolidColorBrush(Color.Parse("#5C6C99"));
    private static readonly IBrush LabelBrush = new SolidColorBrush(Color.Parse("#9AA5BD"));
    private static readonly IBrush LabelBackBrush = new SolidColorBrush(Color.Parse("#CC0B1020"));
    private static readonly IBrush OutlineBrush = new SolidColorBrush(Color.Parse("#0B1020"));
    private static readonly Typeface LabelTypeface = new Typeface(FontFamily.Default);

    /// <summary>所有线路合成的一个图形（平面坐标）。数据不变它就不变，只建一次。</summary>
    private StreamGeometry? _network;

    /// <summary>站点编号到站点的映射，画方案时由编号查位置。</summary>
    private Dictionary<int, Stop> _stopById = new Dictionary<int, Stop>();

    /// <summary>比例：平面坐标的 1 个单位（1 度纬度）对应多少像素。</summary>
    private double _scale = 1;

    /// <summary>偏移：平面坐标原点画在屏幕上的位置。</summary>
    private Point _offset;

    /// <summary>是否已经设置过初始视野。要等控件有了大小才能设置。</summary>
    private bool _viewReady;

    /// <summary>正在拖动时，按下鼠标的位置；没在拖动时为 null。</summary>
    private Point? _dragStart;

    /// <summary>开始拖动那一刻的偏移。</summary>
    private Point _offsetAtDragStart;

    static MapView()
    {
        // 这两个属性一变，框架就自动重新调用 Render。
        AffectsRender<MapView>(ServiceProperty, PlanProperty, PanelAreaProperty);
    }

    /// <summary>
    /// 创建地图控件。
    /// </summary>
    public MapView()
    {
        // 画到控件范围外面的部分裁掉。
        ClipToBounds = true;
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

    // ------------------------------------------------------------ 坐标换算

    /// <summary>
    /// 第一步换算：经纬度 → 平面坐标。x 向东为正，y 向南为正（和屏幕的 y 轴方向一致）。
    /// </summary>
    /// <param name="stop">站点。</param>
    /// <returns>平面坐标，单位是“度”。</returns>
    private static Point ToWorld(Stop stop)
    {
        return new Point(
            (stop.Longitude - OriginLongitude) * LongitudeFactor,
            OriginLatitude - stop.Latitude);
    }

    /// <summary>
    /// 第二步换算：平面坐标 → 屏幕像素。
    /// </summary>
    /// <param name="world">平面坐标。</param>
    /// <returns>屏幕上的位置。</returns>
    private Point ToScreen(Point world)
    {
        return new Point(world.X * _scale + _offset.X, world.Y * _scale + _offset.Y);
    }

    /// <summary>
    /// 判断一个站点有没有填位置。手动录入的站点经纬度是 0，画不出来。
    /// </summary>
    /// <param name="stop">站点。</param>
    /// <returns>有位置返回 true。</returns>
    private static bool HasPosition(Stop stop)
    {
        return stop.Latitude != 0 || stop.Longitude != 0;
    }

    // ------------------------------------------------------------ 数据和视野

    /// <summary>
    /// 属性变化时由框架调用：数据换了就重建线网图形，选中的方案换了就把视野移到这个方案上。
    /// </summary>
    /// <param name="change">哪个属性变了。</param>
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == ServiceProperty)
        {
            BuildNetwork();
        }
        else if (change.Property == PlanProperty && Plan != null)
        {
            FitToPlan(Plan.Itinerary);
        }
    }

    /// <summary>
    /// 把所有线路合成一个图形：每条线路是一条依次连接各站的折线。
    /// 用的是平面坐标，和缩放、拖动无关，所以只需要在数据变化时建一次。
    /// </summary>
    private void BuildNetwork()
    {
        _network = null;
        _stopById = new Dictionary<int, Stop>();
        if (Service == null)
        {
            return;
        }

        foreach (Stop stop in Service.Stops)
        {
            _stopById[stop.Id] = stop;
        }

        StreamGeometry geometry = new StreamGeometry();
        using (StreamGeometryContext pen = geometry.Open())
        {
            foreach (Line line in Service.Lines)
            {
                // drawing 表示当前是否正在画一条折线。遇到没有位置的站就断开，从下一个站重新起笔。
                bool drawing = false;
                foreach (int stopId in line.StopIds)
                {
                    Stop stop = _stopById[stopId];
                    if (!HasPosition(stop))
                    {
                        if (drawing)
                        {
                            pen.EndFigure(false);
                            drawing = false;
                        }

                        continue;
                    }

                    if (drawing)
                    {
                        pen.LineTo(ToWorld(stop));
                    }
                    else
                    {
                        pen.BeginFigure(ToWorld(stop), false);
                        drawing = true;
                    }
                }

                if (drawing)
                {
                    pen.EndFigure(false);
                }
            }
        }

        _network = geometry;
    }

    /// <summary>
    /// 设置刚打开时的视野：原点（南京市中心）在控件正中，高度方向能看到主城。
    /// </summary>
    private void ResetView()
    {
        _scale = Bounds.Height / InitialLatitudeSpan;
        _offset = new Point(Bounds.Width / 2, Bounds.Height / 2);
    }

    /// <summary>
    /// 调整比例和偏移，让一个方案的全部站点正好落在控件里，四周留一点边。
    /// </summary>
    /// <param name="plan">方案。</param>
    private void FitToPlan(Itinerary plan)
    {
        if (Bounds.Width <= 0 || Bounds.Height <= 0)
        {
            return;
        }

        // 先求出方案里所有站点在平面坐标里的范围。
        double minX = double.MaxValue;
        double minY = double.MaxValue;
        double maxX = double.MinValue;
        double maxY = double.MinValue;
        foreach (RideSegment segment in plan.Segments)
        {
            foreach (int stopId in segment.StopIds)
            {
                if (!_stopById.TryGetValue(stopId, out Stop? stop) || !HasPosition(stop))
                {
                    continue;
                }

                Point world = ToWorld(stop);
                minX = Math.Min(minX, world.X);
                maxX = Math.Max(maxX, world.X);
                minY = Math.Min(minY, world.Y);
                maxY = Math.Max(maxY, world.Y);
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

        // 横向和纵向各算一个“刚好放下”的比例，取小的那个，两个方向就都放得下。
        double width = Math.Max(maxX - minX, 0.002);
        double height = Math.Max(maxY - minY, 0.002);
        _scale = Math.Min(areaWidth / width, areaHeight / height);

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
        double newScale = Math.Clamp(_scale * factor, 300, 400000);
        factor = newScale / _scale;

        // 要求：鼠标下面的那个地点，缩放前后在屏幕上的位置不变。
        // 屏幕 = 平面 × 比例 + 偏移，比例乘了 factor，解出新的偏移就是下面这个式子。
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
    /// 后画的盖在先画的上面，所以顺序是：背景 → 全部线路 → 站点 → 选中的方案。
    /// </summary>
    /// <param name="context">画图工具。</param>
    public override void Render(DrawingContext context)
    {
        if (!_viewReady && Bounds.Height > 0)
        {
            ResetView();
            _viewReady = true;
        }

        // 背景。画了背景，整个控件范围才能收到鼠标事件。
        context.FillRectangle(BackgroundBrush, new Rect(Bounds.Size));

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
        /// </summary>
        /// <param name="other">另一次绘制。</param>
        /// <returns>区域相同返回 true。</returns>
        public bool Equals(ICustomDrawOperation? other)
        {
            return other is GlassEffect glass && glass._area == _area && glass.Bounds == Bounds;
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

    /// <summary>
    /// 画全部线路。线网图形是用平面坐标建的，这里让画图工具替我们做“乘比例、加偏移”，
    /// 不用自己把几万个点逐个换算。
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

        // 变换会把线宽也一起放大，所以线宽先除以比例，放大后正好是 1 像素。
        Pen pen = new Pen(brush, 1 / _scale);
        Matrix transform = Matrix.CreateScale(_scale, _scale) * Matrix.CreateTranslation(_offset.X, _offset.Y);
        using (context.PushTransform(transform))
        {
            context.DrawGeometry(null, pen, _network);
        }
    }

    /// <summary>
    /// 画站点。看全城时不画；放大到一定程度画圆点；屏幕里的站点足够少时再加上站名。
    /// </summary>
    /// <param name="context">画图工具。</param>
    private void DrawStops(DrawingContext context)
    {
        if (Service == null || _scale < ShowStopsScale)
        {
            return;
        }

        // 只处理落在屏幕里的站点。
        List<Stop> visible = new List<Stop>();
        Rect screen = new Rect(Bounds.Size);
        foreach (Stop stop in Service.Stops)
        {
            if (HasPosition(stop) && screen.Contains(ToScreen(ToWorld(stop))))
            {
                visible.Add(stop);
            }
        }

        foreach (Stop stop in visible)
        {
            context.DrawEllipse(StopBrush, null, ToScreen(ToWorld(stop)), 2.5, 2.5);
        }

        if (visible.Count <= MaxLabeledStops)
        {
            foreach (Stop stop in visible)
            {
                DrawLabel(context, stop.Name, ToScreen(ToWorld(stop)), LabelBrush, 11);
            }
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
        // 每一段换算成屏幕上的一串点。
        List<List<Point>> segmentPoints = new List<List<Point>>();
        foreach (RideSegment segment in plan.Segments)
        {
            List<Point> points = new List<Point>();
            foreach (int stopId in segment.StopIds)
            {
                if (_stopById.TryGetValue(stopId, out Stop? stop) && HasPosition(stop))
                {
                    points.Add(ToScreen(ToWorld(stop)));
                }
            }

            segmentPoints.Add(points);
        }

        // 第一遍：线。先画一条更粗的深色线垫底，彩色线和下面的线网就分得开。
        for (int i = 0; i < segmentPoints.Count; i++)
        {
            List<Point> points = segmentPoints[i];
            Color color = PlanViewModel.SegmentColors[i % PlanViewModel.SegmentColors.Length];
            Pen outline = new Pen(OutlineBrush, 8, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
            Pen line = new Pen(new SolidColorBrush(color), 4, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
            for (int k = 1; k < points.Count; k++)
            {
                context.DrawLine(outline, points[k - 1], points[k]);
            }

            for (int k = 1; k < points.Count; k++)
            {
                context.DrawLine(line, points[k - 1], points[k]);
            }
        }

        // 第二遍：途经站的小圆点。放在线的后面画，圆点才不会被别的段的线盖住。
        for (int i = 0; i < segmentPoints.Count; i++)
        {
            List<Point> points = segmentPoints[i];
            for (int k = 1; k < points.Count - 1; k++)
            {
                context.DrawEllipse(OutlineBrush, null, points[k], 3, 3);
                context.DrawEllipse(Brushes.White, null, points[k], 1.8, 1.8);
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
        if (!_stopById.TryGetValue(stopId, out Stop? stop) || !HasPosition(stop))
        {
            return;
        }

        Point center = ToScreen(ToWorld(stop));
        context.DrawEllipse(Brushes.White, new Pen(new SolidColorBrush(color), 3), center, 6, 6);
        DrawLabel(context, prefix + stop.Name, center, Brushes.White, 13, usedAreas);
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
    private static void DrawLabel(
        DrawingContext context,
        string text,
        Point anchor,
        IBrush brush,
        double size,
        List<Rect>? usedAreas = null)
    {
        FormattedText formatted = new FormattedText(
            text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, LabelTypeface, size, brush);
        Point origin = new Point(anchor.X + 12, anchor.Y - formatted.Height / 2);
        Rect back = new Rect(origin.X - 3, origin.Y - 1, formatted.Width + 6, formatted.Height + 2);

        if (usedAreas != null)
        {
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
}