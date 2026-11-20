using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace AvaloniaKit.Effects;

/// <summary>
/// 圆角毛玻璃底层。放在面板内容前面，先模糊已经合成的背景，再画半透明底色。
/// </summary>
public sealed class GlassBackground : Control
{
    /// <summary>覆盖在模糊画面上的底色。</summary>
    public static readonly StyledProperty<IBrush?> BackgroundProperty =
        Panel.BackgroundProperty.AddOwner<GlassBackground>();

    /// <summary>四个圆角共用的半径。</summary>
    public static readonly StyledProperty<double> CornerRadiusProperty =
        AvaloniaProperty.Register<GlassBackground, double>(nameof(CornerRadius));

    /// <summary>模糊强度，0 表示关闭模糊。</summary>
    public static readonly StyledProperty<double> BlurProperty =
        AvaloniaProperty.Register<GlassBackground, double>(nameof(Blur), 3);

    /// <summary>背后画面的饱和度倍数。</summary>
    public static readonly StyledProperty<double> SaturationProperty =
        AvaloniaProperty.Register<GlassBackground, double>(nameof(Saturation), 1);

    /// <summary>只作用于底色的不透明度。</summary>
    public static readonly StyledProperty<double> TintOpacityProperty =
        AvaloniaProperty.Register<GlassBackground, double>(nameof(TintOpacity), 0.1);

    static GlassBackground()
    {
        AffectsRender<GlassBackground>(BackgroundProperty, CornerRadiusProperty, BlurProperty, SaturationProperty, TintOpacityProperty);
    }

    /// <summary>覆盖在模糊画面上的底色。</summary>
    public IBrush? Background
    {
        get { return GetValue(BackgroundProperty); }
        set { SetValue(BackgroundProperty, value); }
    }

    /// <summary>四个圆角共用的半径。</summary>
    public double CornerRadius
    {
        get { return GetValue(CornerRadiusProperty); }
        set { SetValue(CornerRadiusProperty, value); }
    }

    /// <summary>模糊强度，0 表示关闭模糊。</summary>
    public double Blur
    {
        get { return GetValue(BlurProperty); }
        set { SetValue(BlurProperty, value); }
    }

    /// <summary>背后画面的饱和度倍数，1 保留原色。</summary>
    public double Saturation
    {
        get { return GetValue(SaturationProperty); }
        set { SetValue(SaturationProperty, value); }
    }

    /// <summary>底色的不透明度，范围为 0 到 1。</summary>
    public double TintOpacity
    {
        get { return GetValue(TintOpacityProperty); }
        set { SetValue(TintOpacityProperty, value); }
    }

    /// <summary>按照当前视觉层级先模糊背后，再绘制底色。使用四角相同的圆角。</summary>
    /// <param name="context">绘制上下文。</param>
    public override void Render(DrawingContext context)
    {
        Rect bounds = new Rect(Bounds.Size);
        if (bounds.Width <= 0 || bounds.Height <= 0)
        {
            return;
        }

        double radius = Math.Clamp(CornerRadius, 0, Math.Min(bounds.Width, bounds.Height) / 2);
        if (Blur > 0)
        {
            context.Custom(new BackdropBlur(bounds, bounds, (float)radius, (float)Blur, (float)Saturation));
        }

        using (context.PushOpacity(Math.Clamp(TintOpacity, 0, 1)))
        {
            context.DrawRectangle(Background, null, bounds, radius, radius);
        }
    }
}