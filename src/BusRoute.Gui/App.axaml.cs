using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;

using BusRoute.Core;
using BusRoute.Core.Data;
using BusRoute.Core.Routing;
using BusRoute.Gui.ViewModels;
using BusRoute.Gui.Views;

namespace BusRoute.Gui;

/// <summary>
/// 图形界面程序本体，负责加载界面资源、打开数据库（见 <see cref="AppData"/>）并创建主窗口。
/// </summary>
public partial class App : Application
{
    /// <summary>
    /// 加载 App.axaml 里定义的主题和资源。
    /// </summary>
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    /// <summary>
    /// 框架初始化完成后调用：打开数据库，创建主窗口并绑定它的视图模型。
    /// </summary>
    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            TransitDatabase database = AppData.OpenDatabase();
            TransitService service = new TransitService(database, new StoredTravelTime());

            desktop.MainWindow = new MainWindow
            {
                DataContext = new MainViewModel(service),
            };

            // 程序退出时关闭数据库连接。
            desktop.Exit += (sender, args) => database.Dispose();
        }

        base.OnFrameworkInitializationCompleted();
    }
}