namespace AvaloniaKit.Map;

/// <summary>
/// 缓动函数：把匀速的进度（0 到 1）变成不匀速的，让动画起步和停下更柔和。
/// </summary>
public static class Easing
{
    /// <summary>
    /// 慢 – 快 – 慢（三次曲线）。
    /// </summary>
    /// <param name="t">匀速的进度，0 到 1。</param>
    /// <returns>缓动后的进度，0 到 1。</returns>
    public static double CubicInOut(double t)
    {
        return t < 0.5 ? 4 * t * t * t : 1 - Math.Pow(-2 * t + 2, 3) / 2;
    }

    /// <summary>
    /// 快 – 慢（三次曲线），适合“出现”的动画。
    /// </summary>
    /// <param name="t">匀速的进度，0 到 1。</param>
    /// <returns>缓动后的进度，0 到 1。</returns>
    public static double CubicOut(double t)
    {
        return 1 - Math.Pow(1 - t, 3);
    }
}