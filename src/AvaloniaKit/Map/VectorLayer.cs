using Avalonia;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using Avalonia.Threading;

using SkiaSharp;

namespace AvaloniaKit.Map;

/// <summary>
/// 地图上一大批固定的图形（线、点、面）组成的图层，带缓存：每帧只贴一张图。
/// <para>
/// 几千上万个图形每一帧都重新画一遍太慢。所以它把图形画成一张图存起来，
/// 平移时只是把这张图挪一挪，缩放时先把旧图拉伸着顶上，同时在后台线程按新的比例重画一张，画好了再换上。
/// 这样每一帧要做的只是贴一张图，再多的图形也不卡。适合“画好以后基本不变”的内容，比如线网、站点、搜过的范围。
/// </para>
/// <para>
/// 图形用世界坐标给出，和 <see cref="MapCamera"/> 的换算配套：屏幕 = 世界 × 比例 + 偏移。
/// 内容由若干组 <see cref="VectorShape"/> 组成，按先后顺序画，后画的盖在上面。
/// </para>
/// </summary>
public sealed class VectorLayer
{
    /// <summary>缓存图比画面四周各多画出多少（按画面大小的比例），小范围平移时不用重画。</summary>
    private const double Margin = 0.25;

    /// <summary>后台画好一张新图后调用，一般是让控件重画。</summary>
    private readonly Action _onReady;

    /// <summary>要画的各组图形；还没设置时为 null。</summary>
    private IReadOnlyList<VectorShape>? _shapes;

    /// <summary>内容每改一次加 1，用来判断缓存图是不是过时了。</summary>
    private int _version;

    /// <summary>当前用的缓存图；还没画好时为 null。</summary>
    private Snapshot? _current;

    /// <summary>后台是否正在画。同时只画一张。</summary>
    private bool _rendering;

    /// <summary>
    /// 创建图层。
    /// </summary>
    /// <param name="onReady">后台画好一张新图后调用，一般是让控件重画。</param>
    public VectorLayer(Action onReady)
    {
        _onReady = onReady;
    }

    /// <summary>
    /// 设置要画的图形，替换原来的全部内容。缓存图会在下次 <see cref="Draw"/> 时在后台重画。
    /// </summary>
    /// <param name="shapes">各组图形，按先后顺序画。</param>
    public void SetShapes(IReadOnlyList<VectorShape> shapes)
    {
        // 旧图形可能正被后台线程用着，不在这里释放，交给垃圾回收。
        _shapes = shapes;
        _version++;
    }

    /// <summary>
    /// 清空内容：之后什么也不画。
    /// </summary>
    public void Clear()
    {
        _shapes = null;
        _current = null;
        _version++;
    }

    /// <summary>
    /// 画出图层。缓存图过时了就在后台开始重画，这一帧先用旧图顶着（内容换了的话，新图画好之前什么也不画）。
    /// <para>不透明度为 0 时也会准备缓存图，可以用来提前画好，等要显示时直接就有。</para>
    /// </summary>
    /// <param name="context">画图工具。</param>
    /// <param name="size">画面大小。</param>
    /// <param name="scale">当前比例。</param>
    /// <param name="offset">当前偏移。</param>
    /// <param name="opacity">不透明度，0 到 1。改它不用重画缓存图。</param>
    /// <param name="renderScaling">屏幕的缩放倍数（高分屏是 1.5、2 等），缓存图按实际像素画才清楚。</param>
    public void Draw(DrawingContext context, Size size, double scale, Point offset, double opacity, double renderScaling)
    {
        if (_shapes == null || size.Width <= 0 || size.Height <= 0)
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
        if (_rendering || _shapes == null)
        {
            return;
        }

        _rendering = true;
        IReadOnlyList<VectorShape> shapes = _shapes;
        int version = _version;

        // 缓存图覆盖的范围（屏幕坐标）：画面四周各多出 Margin。
        Rect area = new Rect(
            -size.Width * Margin, -size.Height * Margin, size.Width * (1 + 2 * Margin), size.Height * (1 + 2 * Margin));

        Task.Run(() =>
        {
            SKImage? image = null;
            try
            {
                image = Render(shapes, area, scale, offset, renderScaling);
            }
            finally
            {
                Dispatcher.UIThread.Post(() =>
                {
                    _rendering = false;
                    if (image != null)
                    {
                        // 旧图不在这里释放：渲染线程可能落后几帧，还在画引用它的绘制命令，
                        // 提前释放会让它读到已经还给系统的内存（macOS 上表现为堆损坏崩溃）。
                        // 没有人再引用旧图时，由垃圾回收释放，见 Snapshot 的析构函数。
                        _current = new Snapshot(image, version, area, scale, offset, renderScaling);
                    }

                    _onReady();
                });
            }
        });
    }

    /// <summary>
    /// 把图形画成一张图（在后台线程里调用）。
    /// </summary>
    /// <param name="shapes">各组图形。</param>
    /// <param name="area">图覆盖的屏幕范围。</param>
    /// <param name="scale">比例。</param>
    /// <param name="offset">偏移。</param>
    /// <param name="renderScaling">屏幕的缩放倍数。</param>
    /// <returns>画好的图。</returns>
    private static SKImage Render(IReadOnlyList<VectorShape> shapes, Rect area, double scale, Point offset, double renderScaling)
    {
        int pixelWidth = Math.Max((int)Math.Ceiling(area.Width * renderScaling), 1);
        int pixelHeight = Math.Max((int)Math.Ceiling(area.Height * renderScaling), 1);

        // 世界坐标 → 图上的像素：先按 屏幕 = 世界 × 比例 + 偏移 换成屏幕坐标，
        // 再减去图的左上角，最后乘屏幕的缩放倍数。
        // 先把路径换成像素坐标再画，而不是让画布带着放大倍数去画：后者线宽也会跟着放大，算起来误差大。
        SKMatrix matrix = SKMatrix.CreateScaleTranslation(
            (float)(scale * renderScaling),
            (float)(scale * renderScaling),
            (float)((offset.X - area.X) * renderScaling),
            (float)((offset.Y - area.Y) * renderScaling));
        using SKSurface surface = SKSurface.Create(new SKImageInfo(pixelWidth, pixelHeight, SKColorType.Rgba8888, SKAlphaType.Premul));
        SKCanvas canvas = surface.Canvas;
        canvas.Clear(SKColors.Transparent);
        foreach (VectorShape shape in shapes)
        {
            if (shape.Color.A == 0)
            {
                continue;
            }

            using SKPath pixels = new SKPath(shape.Path);
            pixels.Transform(matrix);
            using SKPaint paint = new SKPaint
            {
                Color = new SKColor(shape.Color.R, shape.Color.G, shape.Color.B, shape.Color.A),
                IsAntialias = true,
            };

            if (shape.Kind == VectorShapeKind.Areas)
            {
                paint.Style = SKPaintStyle.Fill;
            }
            else
            {
                // 线和点都是描边：点是长度为 0 的线段，两头的圆头合起来就是一个圆点，直径就是线宽。
                paint.Style = SKPaintStyle.Stroke;
                paint.StrokeWidth = (float)(shape.Size * renderScaling);
                paint.StrokeJoin = SKStrokeJoin.Round;
                paint.StrokeCap = SKStrokeCap.Round;
            }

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
        /// <summary>这张图占的内存（字节），告诉垃圾回收器，让它知道该早点回收。</summary>
        private readonly long _bytes = AddPressure(Image);

        /// <summary>
        /// 没有人再引用这张图（图层换了新图，渲染线程也不再画它）时，释放图的内存。
        /// </summary>
        ~Snapshot()
        {
            Image.Dispose();
            GC.RemoveMemoryPressure(_bytes);
        }

        /// <summary>
        /// 把图占的内存告诉垃圾回收器。图的像素在 Skia 那边，回收器自己看不到，不告诉它的话旧图会堆积很久才释放。
        /// </summary>
        /// <param name="image">图。</param>
        /// <returns>图占的字节数。</returns>
        private static long AddPressure(SKImage image)
        {
            long bytes = (long)image.Width * image.Height * 4;
            GC.AddMemoryPressure(bytes);
            return bytes;
        }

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