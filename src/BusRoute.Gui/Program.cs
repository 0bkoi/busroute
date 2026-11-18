using System;

using Avalonia;

namespace BusRoute.Gui;

sealed class Program
{
    // Initialization code. Don't use any Avalonia, third-party APIs or any
    // SynchronizationContext-reliant code before AppMain is called: things aren't initialized
    // yet and stuff might break.
    [STAThread]
    public static void Main(string[] args) => BuildAvaloniaApp()
        .StartWithClassicDesktopLifetime(args);

    // Avalonia configuration, don't remove; also used by visual designer.
    public static AppBuilder BuildAvaloniaApp()
    {
        AppBuilder builder = AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .With(X11Options())
#if DEBUG
            .WithDeveloperTools()
#endif
            .WithInterFont()
            .LogToTrace();

        if (OperatingSystem.IsLinux())
        {
            // 4K 下，带四周余量的一张地图缓存图约 71 MiB，超过 Avalonia 默认的约 28 MiB。
            // 给线网、搜索范围和底图瓦片留出显存缓存，避免拖动时反复上传同一批图。
            // 这是缓存上限，Skia 按实际使用量分配，软件渲染时不使用它。
            builder.With(new SkiaOptions { MaxGpuResourceSizeBytes = 256L * 1024 * 1024 });
        }

        // BUSROUTE_RENDER=wayland：在 Wayland 桌面上直接用框架的 Wayland 后端（12.1 起有，还是实验性的），
        // 不经过 XWayland；用不了时自动退回 X11。
        if (OperatingSystem.IsLinux() && RenderChoice() == "wayland")
        {
            builder = builder.UseWaylandWithFallback();
        }

        return builder;
    }

    /// <summary>
    /// 环境变量 BUSROUTE_RENDER 的值（小写）；没设置时是空字符串。
    /// </summary>
    /// <returns>选择的画图方式。</returns>
    private static string RenderChoice()
    {
        return Environment.GetEnvironmentVariable("BUSROUTE_RENDER")?.ToLowerInvariant() ?? "";
    }

    /// <summary>
    /// Linux（X11）上用什么画图。默认和框架一样：先试 GLX（OpenGL），不行就用处理器画。
    /// 设置环境变量 BUSROUTE_RENDER 可以换一种先试，用来比较哪种在这台机器上更流畅：
    /// glx、egl、vulkan、software（处理器）；wayland 见 <see cref="BuildAvaloniaApp"/>。在 Windows 和 macOS 上不起作用。
    /// </summary>
    /// <returns>X11 的选项。</returns>
    private static X11PlatformOptions X11Options()
    {
        X11RenderingMode first = RenderChoice() switch
        {
            "egl" => X11RenderingMode.Egl,
            "vulkan" => X11RenderingMode.Vulkan,
            "software" => X11RenderingMode.Software,
            _ => X11RenderingMode.Glx,
        };
        return new X11PlatformOptions { RenderingMode = new[] { first, X11RenderingMode.Software } };
    }
}