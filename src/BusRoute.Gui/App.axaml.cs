using System;
using System.IO;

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
/// 图形界面程序本体，负责加载界面资源、打开数据库并创建主窗口。
/// </summary>
public partial class App : Application
{
    /// <summary>数据库文件名，和程序放在同一个目录。</summary>
    private const string DatabaseFileName = "busroute.db";

    /// <summary>随程序附带的南京公交数据，第一次运行时自动导入。</summary>
    private const string BundledDataFile = "nanjing-amap.json";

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
            TransitDatabase database = OpenDatabase();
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

    /// <summary>
    /// 打开数据库。数据库文件是第一次创建时，写入默认账号并导入随程序附带的南京公交数据。
    /// </summary>
    /// <returns>已打开的数据库。</returns>
    private static TransitDatabase OpenDatabase()
    {
        // 数据库默认放在程序旁边；设置了环境变量 BUSROUTE_DB 时改用它指定的文件（测试时用）。
        string path = Environment.GetEnvironmentVariable("BUSROUTE_DB")
            ?? Path.Combine(AppContext.BaseDirectory, DatabaseFileName);
        bool isNew = !File.Exists(path);

        TransitDatabase database = new TransitDatabase(path);
        SampleData.SeedIfEmpty(database);

        string bundled = Path.Combine(AppContext.BaseDirectory, "data", BundledDataFile);
        if (isNew && File.Exists(bundled))
        {
            // 示例线路只有几条，有真实数据时用真实数据替换。
            database.ClearTransitData();
            DataImporter.Import(database, bundled);
        }

        return database;
    }
}