namespace BusRoute.Core.Data;

/// <summary>
/// 程序数据放在哪里，以及第一次运行时怎么准备好数据库。
/// 命令行版和图形界面版都通过它打开数据库，所以两个程序用的是同一份数据：
/// 在一个程序里加的线路、账号，另一个程序里也能看到。
/// </summary>
public static class AppData
{
    /// <summary>数据库文件名。</summary>
    public const string DatabaseFileName = "busroute.db";

    /// <summary>随程序附带的南京公交数据文件，放在程序旁边的 data 目录里。</summary>
    public const string BundledDataFileName = "nanjing-amap.json";

    /// <summary>
    /// 存放程序数据的目录。用的是操作系统规定的“每个用户自己的程序数据目录”：
    /// Windows 上是 %LOCALAPPDATA%\BusRoute，Linux 上是 ~/.local/share/BusRoute。
    /// 目录不存在时自动创建。
    /// </summary>
    public static string Directory
    {
        get
        {
            string root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string directory = Path.Combine(root, "BusRoute");
            System.IO.Directory.CreateDirectory(directory);
            return directory;
        }
    }

    /// <summary>
    /// 数据库文件的位置：默认在 <see cref="Directory"/> 里；
    /// 设置了环境变量 BUSROUTE_DB 时改用它指定的文件（测试时用，免得动到平时用的数据）。
    /// </summary>
    public static string DatabasePath
    {
        get
        {
            return Environment.GetEnvironmentVariable("BUSROUTE_DB") ?? Path.Combine(Directory, DatabaseFileName);
        }
    }

    /// <summary>随程序附带的南京公交数据文件的位置。</summary>
    public static string BundledDataPath
    {
        get { return Path.Combine(AppContext.BaseDirectory, "data", BundledDataFileName); }
    }

    /// <summary>
    /// 打开程序的数据库。两个程序启动时都调用它。
    /// </summary>
    /// <returns>已打开的数据库。</returns>
    public static TransitDatabase OpenDatabase()
    {
        return OpenDatabase(DatabasePath, BundledDataPath);
    }

    /// <summary>
    /// 打开指定的数据库文件。文件是第一次创建时，先写入默认账号和几条示例线路，
    /// 有附带的南京公交数据就用它替换示例线路。以后再打开时不再导入，保留用户做过的修改。
    /// </summary>
    /// <param name="databasePath">数据库文件。</param>
    /// <param name="bundledDataPath">附带的公交数据文件；不存在时只有示例线路。</param>
    /// <returns>已打开的数据库。</returns>
    public static TransitDatabase OpenDatabase(string databasePath, string bundledDataPath)
    {
        bool isNew = !File.Exists(databasePath);
        TransitDatabase database = new TransitDatabase(databasePath);

        // 默认账号（管理员 admin、普通用户 user）和示例线路；库里已经有数据时什么也不做。
        SampleData.SeedIfEmpty(database);

        if (isNew && File.Exists(bundledDataPath))
        {
            database.ClearTransitData();
            DataImporter.Import(database, bundledDataPath);
        }

        return database;
    }
}