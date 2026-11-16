using System.Text;

using BusRoute.Core;
using BusRoute.Core.Data;
using BusRoute.Core.Model;
using BusRoute.Core.Routing;

using Spectre.Console;

namespace BusRoute.Cli;

/// <summary>
/// 命令行版的入口。
/// 不带参数运行时进入交互菜单；带参数时直接查询并退出：
/// <c>busroute query 起点 终点</c> 查路线，<c>busroute line 线路名</c> 查车次，
/// <c>busroute import 文件</c> 导入数据，<c>busroute export 文件</c> 导出数据。
/// </summary>
internal static class Program
{
    /// <summary>数据库文件名，和程序放在同一个目录。</summary>
    private const string DatabaseFileName = "busroute.db";

    /// <summary>
    /// 程序入口。
    /// </summary>
    /// <param name="args">命令行参数。</param>
    /// <returns>退出码：0 表示成功，1 表示参数错误或没有查到结果。</returns>
    private static int Main(string[] args)
    {
        // Windows 的控制台默认不是 UTF-8，不设置的话输出的中文会乱码。
        Console.OutputEncoding = Encoding.UTF8;

        // 输入编码只在 Windows 上设置：设为 Unicode 后系统按宽字符读键盘，中文才不会丢。
        // Linux 和 macOS 的终端本来就是 UTF-8，不需要改。
        if (OperatingSystem.IsWindows())
        {
            Console.InputEncoding = Encoding.Unicode;
        }

        // 数据库默认放在程序旁边；设置了环境变量 BUSROUTE_DB 时改用它指定的文件（测试时用）。
        string databasePath = Environment.GetEnvironmentVariable("BUSROUTE_DB")
            ?? Path.Combine(AppContext.BaseDirectory, DatabaseFileName);
        using TransitDatabase database = new TransitDatabase(databasePath);

        // 第一次运行时写入预设的线路和默认账号。
        SampleData.SeedIfEmpty(database);

        TransitService service = new TransitService(database, new StoredTravelTime());

        if (args.Length > 0)
        {
            return RunCommand(service, args);
        }

        RunInteractive(service);
        return 0;
    }

    /// <summary>
    /// 非交互模式：按命令行参数执行一次查询。
    /// </summary>
    /// <param name="service">公交服务。</param>
    /// <param name="args">命令行参数。</param>
    /// <returns>退出码。</returns>
    private static int RunCommand(TransitService service, string[] args)
    {
        if (args[0] == "query" && args.Length == 3)
        {
            List<Stop> fromMatches = service.FindStops(args[1]);
            List<Stop> toMatches = service.FindStops(args[2]);
            if (fromMatches.Count == 0 || toMatches.Count == 0)
            {
                AnsiConsole.MarkupLine("[red]找不到起点或终点站。[/]");
                return 1;
            }

            // FindStops 把完全同名的排在最前面，取第一个。
            return QueryMenu.ShowRoutes(service, fromMatches[0], toMatches[0]) ? 0 : 1;
        }

        if (args[0] == "line" && args.Length == 2)
        {
            return QueryMenu.ShowLines(service, args[1]) ? 0 : 1;
        }

        if (args[0] == "import" && (args.Length == 2 || (args.Length == 3 && args[2] == "--clear")))
        {
            // 带 --clear 时先清空现有的线路和站点，避免示例线路和真实数据混在一起。
            if (args.Length == 3)
            {
                service.Database.ClearTransitData();
            }

            return AdminMenu.ImportFile(service, args[1]) ? 0 : 1;
        }

        if (args[0] == "export" && args.Length == 2)
        {
            return AdminMenu.ExportFile(service, args[1]) ? 0 : 1;
        }

        AnsiConsole.MarkupLine("用法：");
        AnsiConsole.MarkupLine("  busroute                    进入交互菜单");
        AnsiConsole.MarkupLine("  busroute query 起点 终点    查询乘车方案");
        AnsiConsole.MarkupLine("  busroute line 线路名        查询线路经过的站点");
        AnsiConsole.MarkupLine("  busroute import 文件 [[--clear]]  从 JSON 文件批量导入线路，--clear 表示先清空");
        AnsiConsole.MarkupLine("  busroute export 文件        把全部线路导出到 JSON 文件");
        return 1;
    }

    /// <summary>
    /// 交互模式：先登录，再按身份进入普通用户菜单或管理员菜单。
    /// </summary>
    /// <param name="service">公交服务。</param>
    private static void RunInteractive(TransitService service)
    {
        while (true)
        {
            Ui.Title("公交路线自动化选择系统");
            string choice = Ui.Menu("请选择", new string[] { "登录", "注册普通用户", "退出" });

            if (choice == "退出")
            {
                return;
            }

            if (choice == "注册普通用户")
            {
                Register(service);
                continue;
            }

            UserAccount? user = Login(service);
            if (user == null)
            {
                continue;
            }

            // 题目要求：普通用户和管理员分别进入不同的界面。
            if (user.Role == UserRole.Admin)
            {
                AdminMenu.Run(service, user);
            }
            else
            {
                QueryMenu.Run(service, user);
            }
        }
    }

    /// <summary>
    /// 登录：输入用户名和密码。
    /// </summary>
    /// <param name="service">公交服务。</param>
    /// <returns>登录成功返回账号；失败返回 null。</returns>
    private static UserAccount? Login(TransitService service)
    {
        AnsiConsole.MarkupLine(
            "[grey]默认账号：管理员 " + SampleData.AdminName + " / " + SampleData.AdminPassword +
            "，普通用户 " + SampleData.UserName + " / " + SampleData.UserPassword + "[/]");

        string name = Ui.AskText("用户名：");
        string password = AnsiConsole.Prompt(new TextPrompt<string>("密码：").Secret());

        UserAccount? user = service.Database.CheckLogin(name, password);
        if (user == null)
        {
            AnsiConsole.MarkupLine("[red]用户名或密码错误。[/]");
            Ui.Pause();
        }

        return user;
    }

    /// <summary>
    /// 注册一个普通用户。
    /// </summary>
    /// <param name="service">公交服务。</param>
    private static void Register(TransitService service)
    {
        string name = Ui.AskText("新用户名：");
        string password = AnsiConsole.Prompt(new TextPrompt<string>("密码：").Secret());

        try
        {
            service.Database.AddUser(name, password, UserRole.User);
            AnsiConsole.MarkupLine("[green]注册成功，请登录。[/]");
        }
        catch (InvalidOperationException ex)
        {
            Ui.Error(ex.Message);
        }

        Ui.Pause();
    }
}