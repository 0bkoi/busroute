using Avalonia;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;

using SkiaSharp;

namespace AvaloniaKit.Effects;

/// <summary>
/// 毛玻璃效果：把已经画好的画面里一块圆角矩形区域模糊掉，并把颜色加浓一些。
/// 用法：在控件的 Render 里最后调用 <c>context.Custom(new BackdropBlur(...))</c>，
/// 它会处理这个控件之前画好的内容；浮在上面的面板再用半透明的底色，就是毛玻璃的样子。
/// Avalonia 自带的画图工具做不了“模糊已经画好的内容”，所以这里直接用它底层的 Skia 画图库。
/// </summary>
public sealed class BackdropBlur : ICustomDrawOperation
{
    /// <summary>要模糊的区域。</summary>
    private readonly Rect _area;

    /// <summary>圆角半径。</summary>
    private readonly float _cornerRadius;

    /// <summary>模糊程度。</summary>
    private readonly float _blur;

    /// <summary>颜色加浓的倍数，1 是不变。</summary>
    private readonly float _saturation;

    /// <summary>
    /// 创建一次毛玻璃绘制。
    /// </summary>
    /// <param name="bounds">整个控件的范围。</param>
    /// <param name="area">要模糊的区域。</param>
    /// <param name="cornerRadius">圆角半径，和面板的圆角一致。</param>
    /// <param name="blur">模糊程度，数值越大越模糊，0 是不模糊。</param>
    /// <param name="saturation">颜色加浓的倍数。模糊会让颜色发灰，加浓一些更有玻璃的质感。</param>
    public BackdropBlur(Rect bounds, Rect area, float cornerRadius, float blur, float saturation = 1.6f)
    {
        Bounds = bounds;
        _area = area;
        _cornerRadius = cornerRadius;
        _blur = blur;
        _saturation = saturation;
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
    /// 总是回答“不同”：后面的画面随时在变，每次都要重新模糊。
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
        if (feature == null || _blur <= 0 || _area.Width <= 0)
        {
            // 没有用 Skia 画图（极少见），或者不模糊：什么也不做。
            return;
        }

        using ISkiaSharpApiLease lease = feature.Lease();
        SKCanvas canvas = lease.SkCanvas;

        SKRect rect = new SKRect((float)_area.Left, (float)_area.Top, (float)_area.Right, (float)_area.Bottom);
        using SKRoundRect shape = new SKRoundRect(rect, _cornerRadius, _cornerRadius);

        // 两步处理：先模糊，再把颜色加浓。加浓用“颜色矩阵”，把每个像素的颜色往远离灰色的方向拉。
        using SKImageFilter blur = SKImageFilter.CreateBlur(_blur, _blur);
        using SKColorFilter saturate = SKColorFilter.CreateColorMatrix(SaturationMatrix(_saturation));
        using SKImageFilter glass = SKImageFilter.CreateColorFilter(saturate, blur);

        // 先把画图范围限制在圆角矩形里；再开一个“图层”，让它把范围内已经画好的内容取出来、处理后放回去。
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
    public static float[] SaturationMatrix(float amount)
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