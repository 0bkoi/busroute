using Avalonia;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using Avalonia.Threading;

using SkiaSharp;

namespace AvaloniaKit.Map;

/// <summary>
/// 一大批折线（比如整个城市的公交线网，十几万个点）组成的图层。
/// <para>
/// 这么多点每一帧都重新描一遍太慢（一帧上百毫秒）。所以它把折线画成一张图存起来，
/// 平移时只是把这张图挪一挪，缩放时先把旧图拉伸着顶上，同时在后台线程按新的比例重画一张，画好了再换上。
/// 这样每一帧要做的只是贴一张图，再多的线也不卡。
/// </para>
/// <para>
/// 折线用世界坐标给出，和 <see cref="MapCamera"/> 的换算配套：屏幕 = 世界 × 比例 + 偏移。
/// </para>
/// <para>
/// 一层里可以有两种线：普通的线用整层的颜色和线宽（<see cref="Color"/>、<see cref="Width"/>）；
/// 自带颜色的“强调线”（比如地铁的官方颜色）用 <see cref="AccentWidth"/>、<see cref="AccentOpacity"/>，画在普通线上面。
/// 合在一层里，每帧只贴一张图。
/// </para>
/// </summary>
public sealed class PolylineLayer
{
    /// <summary>缓存图比画面四周各多画出多少（按画面大小的比例），小范围平移时不用重画。</summary>
    private const double Margin = 0.25;

    /// <summary>后台画好一张新图后调用，一般是让控件重画。</summary>
    private readonly Action _onReady;

    /// <summary>
    /// 要画的路径（世界坐标），同一种颜色的折线合成一条。
    /// 颜色为 null 的那一组用整层的颜色 <see cref="Color"/>。
    /// </summary>
    private List<(SKPath Path, Color? Color)>? _groups;

    /// <summary>内容或样式每改一次加 1，用来判断缓存图是不是过时了。</summary>
    private int _version;

    /// <summary>线的颜色。</summary>
    private Color _color = Colors.White;

    /// <summary>线宽（像素）。</summary>
    private double _width = 1;

    /// <summary>强调线的线宽（像素）。</summary>
    private double _accentWidth = 3;

    /// <summary>强调线的不透明度，0 到 1。</summary>
    private double _accentOpacity = 1;

    /// <summary>当前用的缓存图；还没画好时为 null。</summary>
    private Snapshot? _current;

    /// <summary>上一张缓存图。换新图时不马上释放它，因为渲染线程可能还在用。</summary>
    private Snapshot? _previous;

    /// <summary>后台是否正在画。同时只画一张。</summary>
    private bool _rendering;

    /// <summary>
    /// 创建折线图层。
    /// </summary>
    /// <param name="onReady">后台画好一张新图后调用，一般是让控件重画。</param>
    public PolylineLayer(Action onReady)
    {
        _onReady = onReady;
    }

    /// <summary>普通线的颜色（不透明度也算在颜色里）。改了以后会重画缓存图。</summary>
    public Color Color
    {
        get { return _color; }
        set
        {
            if (_color != value)
            {
                _color = value;
                _version++;
            }
        }
    }

    /// <summary>普通线的线宽（像素）。改了以后会重画缓存图。</summary>
    public double Width
    {
        get { return _width; }
        set
        {
            if (_width != value)
            {
                _width = value;
                _version++;
            }
        }
    }

    /// <summary>强调线（自带颜色的线）的线宽（像素）。改了以后会重画缓存图。</summary>
    public double AccentWidth
    {
        get { return _accentWidth; }
        set
        {
            if (_accentWidth != value)
            {
                _accentWidth = value;
                _version++;
            }
        }
    }

    /// <summary>强调线的不透明度，0 到 1；0 表示不画。改了以后会重画缓存图。</summary>
    public double AccentOpacity
    {
        get { return _accentOpacity; }
        set
        {
            if (_accentOpacity != value)
            {
                _accentOpacity = value;
                _version++;
            }
        }
    }

    /// <summary>
    /// 设置要画的折线。
    /// </summary>
    /// <param name="lines">每条折线是一串世界坐标的点，少于两个点的会被跳过。</param>
    public void SetLines(IEnumerable<IReadOnlyList<Point>> lines)
    {
        SKPath path = new SKPath();
        foreach (IReadOnlyList<Point> line in lines)
        {
            AddLine(path, line);
        }

        // 旧路径可能正被后台线程用着，不在这里释放，交给垃圾回收。
        _groups = new List<(SKPath Path, Color? Color)> { (path, null) };
        _version++;
    }

    /// <summary>
    /// 设置要画的折线，有的自带颜色。颜色为 null 的是普通线；有颜色的是强调线，画在普通线上面。
    /// </summary>
    /// <param name="lines">每条折线的点（世界坐标）和颜色，少于两个点的会被跳过。</param>
    public void SetLines(IEnumerable<(IReadOnlyList<Point> Points, Color? Color)> lines)
    {
        // 同一种颜色的折线合成一条路径，画的时候每种颜色只描一次。普通线放在第一组，最先画。
        SKPath plain = new SKPath();
        Dictionary<Color, SKPath> accents = new Dictionary<Color, SKPath>();
        foreach ((IReadOnlyList<Point> points, Color? color) in lines)
        {
            if (color is not Color accent)
            {
                AddLine(plain, points);
                continue;
            }

            if (!accents.TryGetValue(accent, out SKPath? path))
            {
                path = new SKPath();
                accents[accent] = path;
            }

            AddLine(path, points);
        }

        _groups = new List<(SKPath Path, Color? Color)> { (plain, null) };
        _groups.AddRange(accents.Select(entry => (entry.Value, (Color?)entry.Key)));
        _version++;
    }

    /// <summary>
    /// 把一条折线加进路径。
    /// </summary>
    /// <param name="path">路径。</param>
    /// <param name="line">折线的点（世界坐标），少于两个点时跳过。</param>
    private static void AddLine(SKPath path, IReadOnlyList<Point> line)
    {
        if (line.Count < 2)
        {
            return;
        }

        path.MoveTo((float)line[0].X, (float)line[0].Y);
        for (int i = 1; i < line.Count; i++)
        {
            path.LineTo((float)line[i].X, (float)line[i].Y);
        }
    }

    /// <summary>
    /// 画出图层。缓存图过时了就在后台开始重画，这一帧先用旧图顶着。
    /// </summary>
    /// <param name="context">画图工具。</param>
    /// <param name="size">画面大小。</param>
    /// <param name="scale">当前比例。</param>
    /// <param name="offset">当前偏移。</param>
    /// <param name="opacity">不透明度，0 到 1。改它不用重画缓存图。</param>
    /// <param name="renderScaling">屏幕的缩放倍数（高分屏是 1.5、2 等），缓存图按实际像素画才清楚。</param>
    public void Draw(DrawingContext context, Size size, double scale, Point offset, double opacity, double renderScaling)
    {
        if (_groups == null || size.Width <= 0 || size.Height <= 0)
        {
            return;
        }

        Snapshot? snapshot = _current;
        if (snapshot == null || !snapshot.Fits(_version, size, scale, offset, renderScaling))
        {
            StartRender(size, scale, offset, renderScaling);
        }

        if (snapshot != null && opacity > 0)
        {
            context.Custom(new ImageDraw(new Rect(size), snapshot, scale, offset, opacity));
        }
    }

    /// <summary>
    /// 在后台线程按当前的视野画一张新的缓存图。已经在画了就什么也不做，等它画完再说。
    /// </summary>
    /// <param name="size">画面大小。</param>
    /// <param name="scale">比例。</param>
    /// <param name="offset">偏移。</param>
    /// <param name="renderScaling">屏幕的缩放倍数。</param>
    private void StartRender(Size size, double scale, Point offset, double renderScaling)
    {
        if (_rendering || _groups == null)
        {
            return;
        }

        _rendering = true;

        // 后台线程不能碰界面线程上会变的东西，所以把要用的值（每组的颜色和线宽）都先取出来。
        List<(SKPath Path, SKColor Color, float Width)> groups = new List<(SKPath Path, SKColor Color, float Width)>();
        foreach ((SKPath path, Color? color) in _groups)
        {
            if (color is Color accent)
            {
                byte alpha = (byte)(accent.A * Math.Clamp(_accentOpacity, 0, 1));
                if (alpha > 0)
                {
                    groups.Add((path, new SKColor(accent.R, accent.G, accent.B, alpha), (float)(_accentWidth * renderScaling)));
                }
            }
            else
            {
                groups.Add((path, new SKColor(_color.R, _color.G, _color.B, _color.A), (float)(_width * renderScaling)));
            }
        }

        int version = _version;

        // 缓存图覆盖的范围（屏幕坐标）：画面四周各多出 Margin。
        Rect area = new Rect(
            -size.Width * Margin, -size.Height * Margin, size.Width * (1 + 2 * Margin), size.Height * (1 + 2 * Margin));

        Task.Run(() =>
        {
            SKImage? image = null;
            try
            {
                image = Render(groups, area, scale, offset, renderScaling);
            }
            finally
            {
                Dispatcher.UIThread.Post(() =>
                {
                    _rendering = false;
                    if (image != null)
                    {
                        // 再上一张图已经过了一整轮，渲染线程不会再用它了，可以释放。
                        _previous?.Image.Dispose();
                        _previous = _current;
                        _current = new Snapshot(image, version, area, scale, offset, renderScaling);
                    }

                    _onReady();
                });
            }
        });
    }

    /// <summary>
    /// 把路径画成一张图（在后台线程里调用）。每组（每种颜色）描一次。
    /// </summary>
    /// <param name="groups">各组的路径（世界坐标）、颜色和线宽（实际像素）。</param>
    /// <param name="area">图覆盖的屏幕范围。</param>
    /// <param name="scale">比例。</param>
    /// <param name="offset">偏移。</param>
    /// <param name="renderScaling">屏幕的缩放倍数。</param>
    /// <returns>画好的图。</returns>
    private static SKImage Render(
        List<(SKPath Path, SKColor Color, float Width)> groups, Rect area, double scale, Point offset, double renderScaling)
    {
        int pixelWidth = Math.Max((int)Math.Ceiling(area.Width * renderScaling), 1);
        int pixelHeight = Math.Max((int)Math.Ceiling(area.Height * renderScaling), 1);

        // 世界坐标 → 图上的像素：先按 屏幕 = 世界 × 比例 + 偏移 换成屏幕坐标，
        // 再减去图的左上角，最后乘屏幕的缩放倍数。
        // 先把路径换成像素坐标再描线，而不是让画布带着放大倍数去描：后者线宽也会跟着放大，算起来误差大。
        SKMatrix matrix = SKMatrix.CreateScaleTranslation(
            (float)(scale * renderScaling),
            (float)(scale * renderScaling),
            (float)((offset.X - area.X) * renderScaling),
            (float)((offset.Y - area.Y) * renderScaling));
        using SKSurface surface = SKSurface.Create(new SKImageInfo(pixelWidth, pixelHeight, SKColorType.Rgba8888, SKAlphaType.Premul));
        SKCanvas canvas = surface.Canvas;
        canvas.Clear(SKColors.Transparent);
        foreach ((SKPath path, SKColor color, float width) in groups)
        {
            using SKPath pixels = new SKPath(path);
            pixels.Transform(matrix);
            using SKPaint paint = new SKPaint
            {
                Color = color,
                StrokeWidth = width,
                Style = SKPaintStyle.Stroke,
                IsAntialias = true,
                StrokeJoin = SKStrokeJoin.Round,
                StrokeCap = SKStrokeCap.Round,
            };
            canvas.DrawPath(pixels, paint);
        }

        return surface.Snapshot();
    }

    /// <summary>
    /// 一张画好的缓存图，以及画它时的视野。
    /// </summary>
    /// <param name="Image">图。</param>
    /// <param name="Version">画它时内容和样式的版本。</param>
    /// <param name="Area">它覆盖的屏幕范围（画它时的屏幕坐标）。</param>
    /// <param name="Scale">画它时的比例。</param>
    /// <param name="Offset">画它时的偏移。</param>
    /// <param name="RenderScaling">画它时屏幕的缩放倍数。</param>
    private sealed record Snapshot(SKImage Image, int Version, Rect Area, double Scale, Point Offset, double RenderScaling)
    {
        /// <summary>
        /// 判断这张图能不能原样用于当前的视野：内容没变、比例没变、而且盖得住整个画面。
        /// </summary>
        /// <param name="version">当前内容和样式的版本。</param>
        /// <param name="size">画面大小。</param>
        /// <param name="scale">当前比例。</param>
        /// <param name="offset">当前偏移。</param>
        /// <param name="renderScaling">屏幕的缩放倍数。</param>
        /// <returns>能用返回 true。</returns>
        public bool Fits(int version, Size size, double scale, Point offset, double renderScaling)
        {
            if (version != Version || renderScaling != RenderScaling || Math.Abs(scale / Scale - 1) > 1e-9)
            {
                return false;
            }

            // 比例相同时，只是整体挪了 (offset - Offset)。挪过以后的范围要盖住整个画面。
            Rect moved = Area.Translate(offset - Offset);
            return moved.Contains(new Rect(size));
        }
    }

    /// <summary>
    /// 把缓存图按当前视野贴到画面上。图是按旧的比例和偏移画的，这里算出从旧到新的变换。
    /// </summary>
    private sealed class ImageDraw : ICustomDrawOperation
    {
        /// <summary>缓存图。</summary>
        private readonly Snapshot _snapshot;

        /// <summary>当前比例。</summary>
        private readonly double _scale;

        /// <summary>当前偏移。</summary>
        private readonly Point _offset;

        /// <summary>不透明度。</summary>
        private readonly double _opacity;

        /// <summary>
        /// 创建一次贴图。
        /// </summary>
        /// <param name="bounds">画面范围。</param>
        /// <param name="snapshot">缓存图。</param>
        /// <param name="scale">当前比例。</param>
        /// <param name="offset">当前偏移。</param>
        /// <param name="opacity">不透明度。</param>
        public ImageDraw(Rect bounds, Snapshot snapshot, double scale, Point offset, double opacity)
        {
            Bounds = bounds;
            _snapshot = snapshot;
            _scale = scale;
            _offset = offset;
            _opacity = opacity;
        }

        /// <summary>这次绘制影响的范围。</summary>
        public Rect Bounds { get; }

        /// <summary>
        /// 不接收鼠标事件。
        /// </summary>
        /// <param name="p">鼠标位置。</param>
        /// <returns>总是 false。</returns>
        public bool HitTest(Point p)
        {
            return false;
        }

        /// <summary>
        /// 总是回答“不同”，每次都重画。
        /// </summary>
        /// <param name="other">另一次绘制。</param>
        /// <returns>总是 false。</returns>
        public bool Equals(ICustomDrawOperation? other)
        {
            return false;
        }

        /// <summary>
        /// 没有要释放的东西（图由图层管理）。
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
                return;
            }

            using ISkiaSharpApiLease lease = feature.Lease();
            SKCanvas canvas = lease.SkCanvas;

            // 旧屏幕坐标 c 和新屏幕坐标 s 的关系：两者对应同一个世界坐标 w，
            // c = w × 旧比例 + 旧偏移，s = w × 新比例 + 新偏移，消去 w 得 s = c × k + (新偏移 − 旧偏移 × k)，k = 新比例 ÷ 旧比例。
            // 图上的像素 p 对应的旧屏幕坐标是 c = p ÷ 屏幕缩放倍数 + 图的左上角。
            double k = _scale / _snapshot.Scale;
            double pixelToScreen = k / _snapshot.RenderScaling;
            double translateX = _snapshot.Area.X * k + _offset.X - _snapshot.Offset.X * k;
            double translateY = _snapshot.Area.Y * k + _offset.Y - _snapshot.Offset.Y * k;

            canvas.Save();
            canvas.Concat(SKMatrix.CreateScaleTranslation(
                (float)pixelToScreen, (float)pixelToScreen, (float)translateX, (float)translateY));
            using SKPaint paint = new SKPaint { Color = SKColors.White.WithAlpha((byte)(Math.Clamp(_opacity, 0, 1) * 255)) };
            canvas.DrawImage(_snapshot.Image, 0, 0, new SKSamplingOptions(SKFilterMode.Linear), paint);
            canvas.Restore();
        }
    }
}