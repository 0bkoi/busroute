using Avalonia;
using Avalonia.Media;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;

namespace AvaloniaKit.Diagnostics;

/// <summary>
/// 探测画面实际是用什么画的：显卡（GPU）还是处理器（CPU，软件渲染）。
/// <para>
/// 用法：在控件的 Render 里调用 <c>context.Custom(new RenderBackendProbe())</c>，它什么也不画，
/// 只在渲染线程真正执行时看一眼 Skia 有没有显卡上下文，把结果记进 <see cref="Description"/>。
/// 框架选不到显卡时会悄悄退回软件渲染，界面照样能用，只是大屏幕上会很卡，所以值得显示出来。
/// </para>
/// </summary>
public sealed class RenderBackendProbe : ICustomDrawOperation
{
    /// <summary>最近一次探测的结果，例如“GPU（OpenGL）”或“CPU（软件渲染）”；还没探测过时是“未知”。</summary>
    public static string Description { get; private set; } = "未知";

    /// <summary>不占地方。</summary>
    public Rect Bounds
    {
        get { return default; }
    }

    /// <summary>
    /// 不参与鼠标命中测试。
    /// </summary>
    /// <param name="p">鼠标位置。</param>
    /// <returns>总是 false。</returns>
    public bool HitTest(Point p)
    {
        return false;
    }

    /// <summary>
    /// 总是回答“不同”，每帧都探测。
    /// </summary>
    /// <param name="other">另一次绘制。</param>
    /// <returns>总是 false。</returns>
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
    /// 在渲染线程上执行：看 Skia 有没有显卡上下文。
    /// </summary>
    /// <param name="context">底层画图工具。</param>
    public void Render(ImmediateDrawingContext context)
    {
        ISkiaSharpApiLeaseFeature? feature = context.TryGetFeature<ISkiaSharpApiLeaseFeature>();
        if (feature == null)
        {
            Description = "不是 Skia";
            return;
        }

        using ISkiaSharpApiLease lease = feature.Lease();
        Description = lease.GrContext == null ? "CPU（软件渲染）" : "GPU（" + lease.GrContext.Backend + "）";
    }
}