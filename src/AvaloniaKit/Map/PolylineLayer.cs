using Avalonia;
using Avalonia.Media;

namespace AvaloniaKit.Map;

/// <summary>
/// 一大批折线（比如整个城市的公交线网，十几万个点）组成的图层，缓存的做法见 <see cref="VectorLayer"/>。
/// <para>
/// 在 <see cref="VectorLayer"/> 上多了一层方便：一层里有两种线，样式可以随时改。
/// 普通的线用整层的颜色和线宽（<see cref="Color"/>、<see cref="Width"/>）；
/// 自带颜色的“强调线”（比如地铁的官方颜色）用 <see cref="AccentWidth"/>、<see cref="AccentOpacity"/>，画在普通线上面。
/// 合在一层里，每帧只贴一张图。
/// </para>
/// </summary>
public sealed class PolylineLayer
{
    /// <summary>真正负责缓存和绘制的图层。</summary>
    private readonly VectorLayer _layer;

    /// <summary>普通线（第一组，颜色为 null）和各种颜色的强调线；样式在画的时候再按当前设置填。</summary>
    private List<(VectorShape Shape, Color? Color)>? _groups;

    /// <summary>内容或样式改过，下次画之前要把新的图形交给 <see cref="_layer"/>。</summary>
    private bool _dirty;

    /// <summary>线的颜色。</summary>
    private Color _color = Colors.White;

    /// <summary>线宽（像素）。</summary>
    private double _width = 1;

    /// <summary>强调线的线宽（像素）。</summary>
    private double _accentWidth = 3;

    /// <summary>强调线的不透明度，0 到 1。</summary>
    private double _accentOpacity = 1;

    /// <summary>
    /// 创建折线图层。
    /// </summary>
    /// <param name="onReady">后台画好一张新图后调用，一般是让控件重画。</param>
    public PolylineLayer(Action onReady)
    {
        _layer = new VectorLayer(onReady);
    }

    /// <summary>普通线的颜色（不透明度也算在颜色里）。改了以后会重画缓存图。</summary>
    public Color Color
    {
        get { return _color; }
        set { SetStyle(ref _color, value); }
    }

    /// <summary>普通线的线宽（像素）。改了以后会重画缓存图。</summary>
    public double Width
    {
        get { return _width; }
        set { SetStyle(ref _width, value); }
    }

    /// <summary>强调线（自带颜色的线）的线宽（像素）。改了以后会重画缓存图。</summary>
    public double AccentWidth
    {
        get { return _accentWidth; }
        set { SetStyle(ref _accentWidth, value); }
    }

    /// <summary>强调线的不透明度，0 到 1；0 表示不画。改了以后会重画缓存图。</summary>
    public double AccentOpacity
    {
        get { return _accentOpacity; }
        set { SetStyle(ref _accentOpacity, value); }
    }

    /// <summary>
    /// 设置要画的折线，全部是普通线。
    /// </summary>
    /// <param name="lines">每条折线是一串世界坐标的点，少于两个点的会被跳过。</param>
    public void SetLines(IEnumerable<IReadOnlyList<Point>> lines)
    {
        SetLines(lines.Select(line => (line, (Color?)null)));
    }

    /// <summary>
    /// 设置要画的折线，有的自带颜色。颜色为 null 的是普通线；有颜色的是强调线，画在普通线上面。
    /// </summary>
    /// <param name="lines">每条折线的点（世界坐标）和颜色，少于两个点的会被跳过。</param>
    public void SetLines(IEnumerable<(IReadOnlyList<Point> Points, Color? Color)> lines)
    {
        // 同一种颜色的折线合成一组，画的时候每种颜色只描一次。普通线放在第一组，最先画。
        List<(IReadOnlyList<Point> Points, Color? Color)> all = lines.ToList();
        _groups = new List<(VectorShape Shape, Color? Color)>
        {
            (VectorShape.Lines(all.Where(line => line.Color == null).Select(line => line.Points), Colors.White, 1), null),
        };
        _groups.AddRange(all
            .Where(line => line.Color != null)
            .GroupBy(line => line.Color!.Value)
            .Select(group => (VectorShape.Lines(group.Select(line => line.Points), group.Key, 1), (Color?)group.Key)));
        _dirty = true;
    }

    /// <summary>
    /// 画出图层。样式或内容改过，就先把按当前样式填好的图形交给缓存图层。
    /// </summary>
    /// <param name="context">画图工具。</param>
    /// <param name="size">画面大小。</param>
    /// <param name="scale">当前比例。</param>
    /// <param name="offset">当前偏移。</param>
    /// <param name="opacity">不透明度，0 到 1。改它不用重画缓存图。</param>
    /// <param name="renderScaling">屏幕的缩放倍数（高分屏是 1.5、2 等），缓存图按实际像素画才清楚。</param>
    public void Draw(DrawingContext context, Size size, double scale, Point offset, double opacity, double renderScaling)
    {
        if (_groups == null)
        {
            return;
        }

        if (_dirty)
        {
            _dirty = false;
            _layer.SetShapes(_groups.Select(group => Styled(group.Shape, group.Color)).ToList());
        }

        _layer.Draw(context, size, scale, offset, opacity, renderScaling);
    }

    /// <summary>
    /// 按当前样式给一组线填上颜色和线宽：普通线用整层的颜色和线宽；强调线用自己的颜色，乘上强调线的不透明度。
    /// </summary>
    /// <param name="shape">这组线。</param>
    /// <param name="accent">强调线的颜色；普通线是 null。</param>
    /// <returns>填好样式的线。</returns>
    private VectorShape Styled(VectorShape shape, Color? accent)
    {
        if (accent is not Color color)
        {
            return shape.WithStyle(_color, _width);
        }

        byte alpha = (byte)(color.A * Math.Clamp(_accentOpacity, 0, 1));
        return shape.WithStyle(Color.FromArgb(alpha, color.R, color.G, color.B), _accentWidth);
    }

    /// <summary>
    /// 改一个样式值：真的变了才标记要重画。
    /// </summary>
    /// <typeparam name="T">值的类型。</typeparam>
    /// <param name="field">存这个值的字段。</param>
    /// <param name="value">新值。</param>
    private void SetStyle<T>(ref T field, T value)
    {
        if (!EqualityComparer<T>.Default.Equals(field, value))
        {
            field = value;
            _dirty = true;
        }
    }
}