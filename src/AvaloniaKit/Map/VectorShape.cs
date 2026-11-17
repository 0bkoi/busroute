using Avalonia;
using Avalonia.Media;

using SkiaSharp;

namespace AvaloniaKit.Map;

/// <summary>
/// <see cref="VectorShape"/> 是哪一种图形。
/// </summary>
public enum VectorShapeKind
{
    /// <summary>线：折线或线段，<see cref="VectorShape.Size"/> 是线宽（像素）。</summary>
    Lines,

    /// <summary>点：圆点，<see cref="VectorShape.Size"/> 是直径（像素），放大缩小时大小不变。</summary>
    Dots,

    /// <summary>面：填充的区域（比如按实际距离算半径的圆），跟着地图一起放大缩小。</summary>
    Areas,
}

/// <summary>
/// <see cref="VectorLayer"/> 里的一组图形：同一种颜色、同一种样式的很多条线、很多个点或很多块面，合成一个路径一次画完。
/// 坐标都是世界坐标。用下面几个静态方法创建。
/// </summary>
public sealed class VectorShape
{
    /// <summary>
    /// 创建一组图形。
    /// </summary>
    /// <param name="path">合在一起的路径（世界坐标）。</param>
    /// <param name="kind">哪一种图形。</param>
    /// <param name="color">颜色（不透明度也算在里面）。</param>
    /// <param name="size">线宽或点的直径（像素）；面用不到。</param>
    private VectorShape(SKPath path, VectorShapeKind kind, Color color, double size)
    {
        Path = path;

        // Skia 的路径第一次被问到范围时才去算并记下来；几个后台线程同时读同一条路径时会同时去写这个记录。
        // 在创建的线程里先算好，以后只读不写。
        _ = path.Bounds;
        Kind = kind;
        Color = color;
        Size = size;
    }

    /// <summary>哪一种图形。</summary>
    public VectorShapeKind Kind { get; }

    /// <summary>颜色（不透明度也算在里面）。</summary>
    public Color Color { get; }

    /// <summary>线宽或点的直径（像素）；面用不到。</summary>
    public double Size { get; }

    /// <summary>合在一起的路径（世界坐标）。创建后不再改动，后台线程可以放心读。</summary>
    internal SKPath Path { get; }

    /// <summary>
    /// 一组折线。
    /// </summary>
    /// <param name="lines">每条折线是一串点，少于两个点的会被跳过。</param>
    /// <param name="color">颜色。</param>
    /// <param name="width">线宽（像素）。</param>
    /// <returns>这组图形。</returns>
    public static VectorShape Lines(IEnumerable<IReadOnlyList<Point>> lines, Color color, double width)
    {
        SKPath path = new SKPath();
        foreach (IReadOnlyList<Point> line in lines)
        {
            if (line.Count < 2)
            {
                continue;
            }

            path.MoveTo((float)line[0].X, (float)line[0].Y);
            for (int i = 1; i < line.Count; i++)
            {
                path.LineTo((float)line[i].X, (float)line[i].Y);
            }
        }

        return new VectorShape(path, VectorShapeKind.Lines, color, width);
    }

    /// <summary>
    /// 一组线段。
    /// </summary>
    /// <param name="segments">每条线段的两头。</param>
    /// <param name="color">颜色。</param>
    /// <param name="width">线宽（像素）。</param>
    /// <returns>这组图形。</returns>
    public static VectorShape Segments(IEnumerable<(Point From, Point To)> segments, Color color, double width)
    {
        SKPath path = new SKPath();
        foreach ((Point from, Point to) in segments)
        {
            path.MoveTo((float)from.X, (float)from.Y);
            path.LineTo((float)to.X, (float)to.Y);
        }

        return new VectorShape(path, VectorShapeKind.Lines, color, width);
    }

    /// <summary>
    /// 一组圆点，放大缩小时大小不变。
    /// </summary>
    /// <param name="points">各点的位置。</param>
    /// <param name="color">颜色。</param>
    /// <param name="diameter">直径（像素）。</param>
    /// <returns>这组图形。</returns>
    public static VectorShape Dots(IEnumerable<Point> points, Color color, double diameter)
    {
        // 每个点是一条长度为 0 的线段，画的时候用圆头描边，就是一个圆点。
        SKPath path = new SKPath();
        foreach (Point point in points)
        {
            path.MoveTo((float)point.X, (float)point.Y);
            path.LineTo((float)point.X, (float)point.Y);
        }

        return new VectorShape(path, VectorShapeKind.Dots, color, diameter);
    }

    /// <summary>
    /// 一组实心圆，半径是世界坐标里的长度，跟着地图一起放大缩小。重叠的部分只算一次，不会越叠越深。
    /// </summary>
    /// <param name="centers">各圆心。</param>
    /// <param name="radius">半径（世界坐标）。</param>
    /// <param name="color">颜色。</param>
    /// <returns>这组图形。</returns>
    public static VectorShape Circles(IEnumerable<Point> centers, double radius, Color color)
    {
        SKPath path = new SKPath();
        foreach (Point center in centers)
        {
            path.AddCircle((float)center.X, (float)center.Y, (float)radius);
        }

        return new VectorShape(path, VectorShapeKind.Areas, color, 0);
    }

    /// <summary>
    /// 同样的图形换一种颜色和大小。路径共用，不复制，很便宜。
    /// </summary>
    /// <param name="color">新颜色。</param>
    /// <param name="size">新的线宽或直径（像素）。</param>
    /// <returns>新的一组图形。</returns>
    public VectorShape WithStyle(Color color, double size)
    {
        return new VectorShape(Path, Kind, color, size);
    }
}