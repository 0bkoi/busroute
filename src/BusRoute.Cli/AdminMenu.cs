using System.Text.Json;

using BusRoute.Core;
using BusRoute.Core.Data;
using BusRoute.Core.Model;

using Spectre.Console;

namespace BusRoute.Cli;

/// <summary>
/// 管理员功能：对线路、站点、用户做增、删、改、查。
/// </summary>
internal static class AdminMenu
{
    /// <summary>
    /// 管理员的主菜单。
    /// </summary>
    /// <param name="service">公交服务。</param>
    /// <param name="user">当前登录的管理员。</param>
    public static void Run(TransitService service, UserAccount user)
    {
        while (true)
        {
            Ui.Title("管理员：" + user.Name);
            Ui.StatusPanel(service);
            string choice = Ui.Menu(
                "请选择功能",
                new string[] { "路线查询", "车次查询", "站点查询", "查看全部线路", "线路管理", "站点管理", "用户管理", "数据管理", "退出登录" });

            if (choice == "退出登录")
            {
                return;
            }

            if (choice == "线路管理")
            {
                ManageLines(service);
            }
            else if (choice == "站点管理")
            {
                ManageStops(service);
            }
            else if (choice == "用户管理")
            {
                ManageUsers(service, user);
            }
            else if (choice == "数据管理")
            {
                ManageData(service);
            }
            else
            {
                QueryMenu.RunQueryChoice(service, choice);
            }
        }
    }

    // ---------------------------------------------------------------- 数据

    /// <summary>
    /// 从文件导入公交数据，并显示导入统计。命令行的 import 命令和管理员菜单都调用它。
    /// </summary>
    /// <param name="service">公交服务。</param>
    /// <param name="path">JSON 文件路径，线路文件或 OpenStreetMap 导出文件都可以。</param>
    /// <returns>导入成功返回 true；文件不存在或格式不对返回 false。</returns>
    public static bool ImportFile(TransitService service, string path)
    {
        try
        {
            // 导入几百上千条线路要一两秒，期间显示一个转动的提示，让用户知道程序没有卡住。
            ImportResult? imported = null;
            AnsiConsole.Status().Start("正在导入 " + Markup.Escape(Path.GetFileName(path)) + " ……", context =>
            {
                imported = DataImporter.Import(service.Database, path);
                service.Reload();
            });
            ImportResult result = imported!;

            Ui.Success("导入完成：新增线路 " + result.LinesAdded + " 条，新增站点 " + result.StopsAdded + " 个。");
            AnsiConsole.MarkupLine(
                "[grey]已存在而跳过 " + result.LinesAlreadyExist + " 条，站点不足两个而无法使用 " +
                result.LinesUnusable + " 条。[/]");
            return true;
        }
        catch (IOException ex)
        {
            Ui.Error("读取文件失败：" + ex.Message);
        }
        catch (JsonException)
        {
            Ui.Error("文件不是合法的 JSON。");
        }
        catch (InvalidDataException ex)
        {
            Ui.Error(ex.Message);
        }

        return false;
    }

    /// <summary>
    /// 把全部线路导出到一个线路文件。命令行的 export 命令和管理员菜单都调用它。
    /// </summary>
    /// <param name="service">公交服务。</param>
    /// <param name="path">要写入的文件路径。</param>
    /// <returns>导出成功返回 true；文件写不进去返回 false。</returns>
    public static bool ExportFile(TransitService service, string path)
    {
        try
        {
            int count = LineFile.Export(service.Database, path);
            Ui.Success("已导出 " + count + " 条线路到 " + Path.GetFullPath(path));
            return true;
        }
        catch (IOException ex)
        {
            Ui.Error("写入文件失败：" + ex.Message);
        }
        catch (UnauthorizedAccessException ex)
        {
            Ui.Error("没有权限写入这个文件：" + ex.Message);
        }

        return false;
    }

    /// <summary>
    /// 找程序自带的南京公交数据文件：优先用高德的（线路全），没有再用 OpenStreetMap 的。
    /// </summary>
    /// <returns>数据文件的路径。</returns>
    private static string FindBundledData()
    {
        string directory = Path.Combine(AppContext.BaseDirectory, "data");
        string amap = Path.Combine(directory, "nanjing-amap.json");
        if (File.Exists(amap))
        {
            return amap;
        }

        return Path.Combine(directory, "nanjing-bus.json");
    }

    /// <summary>
    /// 数据管理菜单：批量导入、导出和清空。
    /// </summary>
    /// <param name="service">公交服务。</param>
    private static void ManageData(TransitService service)
    {
        while (true)
        {
            Ui.Title("数据管理");
            Ui.StatusPanel(service);
            string choice = Ui.Menu("请选择操作", new string[] { "从文件批量导入", "导出到文件", "清空全部线路和站点", "返回" });
            if (choice == "返回")
            {
                return;
            }

            if (choice == "从文件批量导入")
            {
                string defaultPath = FindBundledData();
                string path = Ui.AskText("JSON 文件路径：", defaultPath);

                // 示例线路是编的，和真实数据混在一起会算出不存在的换乘，所以建议先清空。
                if (service.Lines.Length > 0 && AnsiConsole.Confirm("导入前先清空现有的线路和站点吗？", true))
                {
                    service.Database.ClearTransitData();
                }

                ImportFile(service, path);
            }
            else if (choice == "导出到文件")
            {
                string path = Ui.AskText("导出到哪个文件：", "busroute-export.json");
                ExportFile(service, path);
            }
            else if (AnsiConsole.Confirm("确定清空全部线路和站点吗？此操作不能撤销。", false))
            {
                service.Database.ClearTransitData();
                service.Reload();
                Ui.Success("已清空。");
            }

            Ui.Pause();
        }
    }

    // ---------------------------------------------------------------- 线路

    /// <summary>
    /// 线路管理菜单。
    /// </summary>
    /// <param name="service">公交服务。</param>
    private static void ManageLines(TransitService service)
    {
        while (true)
        {
            Ui.Title("线路管理");
            string choice = Ui.Menu("请选择操作", new string[] { "新增线路", "修改线路", "删除线路", "查看全部线路", "返回" });
            if (choice == "返回")
            {
                return;
            }

            // 数据库操作出错（重名、数据不合法等）时显示原因，不让程序退出。
            try
            {
                if (choice == "新增线路")
                {
                    AddLine(service);
                }
                else if (choice == "修改线路")
                {
                    EditLine(service);
                }
                else if (choice == "删除线路")
                {
                    DeleteLine(service);
                }
                else
                {
                    QueryMenu.ShowLineSummary(service);
                }
            }
            catch (InvalidOperationException ex)
            {
                Ui.Error(ex.Message);
            }
            catch (ArgumentException ex)
            {
                Ui.Error(ex.Message);
            }

            // 数据可能改了，重新读入并建图。
            service.Reload();
            Ui.Pause();
        }
    }

    /// <summary>
    /// 增：录入一条新线路。
    /// </summary>
    /// <param name="service">公交服务。</param>
    private static void AddLine(TransitService service)
    {
        string name = Ui.AskText("线路名：").Trim();
        string firstBus = Ui.AskTime("首班车时间", "06:00");
        string lastBus = Ui.AskTime("末班车时间", "22:00");

        int[]? stopIds = AskStopSequence(service);
        if (stopIds == null)
        {
            return;
        }

        int[]? minutes = AskMinutes(service, stopIds);
        if (minutes == null)
        {
            return;
        }

        service.Database.AddLine(name, firstBus, lastBus, stopIds, minutes);
        Ui.Success("线路“" + name + "”已保存。");
    }

    /// <summary>
    /// 改：修改一条线路的名称、首末班时间，或者重新录入站点和站间时间。
    /// </summary>
    /// <param name="service">公交服务。</param>
    private static void EditLine(TransitService service)
    {
        Line? line = Ui.PickLine(service, "选择要修改的线路");
        if (line == null)
        {
            return;
        }

        string what = Ui.Menu("修改什么", new string[] { "线路名", "首末班时间", "站点和站间时间", "取消" });

        string name = line.Name;
        string firstBus = line.FirstBus;
        string lastBus = line.LastBus;
        int[] stopIds = line.StopIds;
        int[] minutes = line.MinutesToNext;

        if (what == "线路名")
        {
            name = Ui.AskText("新的线路名：", line.Name).Trim();
        }
        else if (what == "首末班时间")
        {
            firstBus = Ui.AskTime("首班车时间", line.FirstBus);
            lastBus = Ui.AskTime("末班车时间", line.LastBus);
        }
        else if (what == "站点和站间时间")
        {
            AnsiConsole.MarkupLine("当前：[grey]" + Ui.JoinStopNames(service, line.StopIds) + "[/]");
            int[]? newStops = AskStopSequence(service);
            if (newStops == null)
            {
                return;
            }

            int[]? newMinutes = AskMinutes(service, newStops);
            if (newMinutes == null)
            {
                return;
            }

            stopIds = newStops;
            minutes = newMinutes;
        }
        else
        {
            return;
        }

        // 改名时不能和别的线路重名。
        Line? sameName = service.Database.FindLineByName(name);
        if (sameName != null && sameName.Id != line.Id)
        {
            Ui.Error("线路“" + name + "”已存在。");
            return;
        }

        service.Database.UpdateLine(new Line(line.Id, name, firstBus, lastBus, stopIds, minutes));
        Ui.Success("线路已修改。");
    }

    /// <summary>
    /// 删：删除一条线路。
    /// </summary>
    /// <param name="service">公交服务。</param>
    private static void DeleteLine(TransitService service)
    {
        Line? line = Ui.PickLine(service, "选择要删除的线路");
        if (line == null)
        {
            return;
        }

        if (AnsiConsole.Confirm("确定删除线路“" + Markup.Escape(line.Name) + "”吗？", false))
        {
            service.Database.DeleteLine(line.Id);
            Ui.Success("线路已删除。");
        }
    }

    /// <summary>
    /// 让管理员输入一条线路依次经过的站名，用逗号分隔。不存在的站点经确认后自动新建。
    /// </summary>
    /// <param name="service">公交服务。</param>
    /// <returns>站点编号数组；输入不合法或管理员取消时返回 null。</returns>
    private static int[]? AskStopSequence(TransitService service)
    {
        string text = Ui.AskText("依次经过的站名（用逗号分隔）：");

        // 中文逗号和顿号也当作分隔符。
        string[] names = text.Split(
            new char[] { ',', '，', '、' },
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        if (names.Length < 2)
        {
            Ui.Error("线路至少要有两个站点。");
            return null;
        }

        int[] stopIds = new int[names.Length];
        for (int i = 0; i < names.Length; i++)
        {
            Stop? stop = service.Database.FindStopByName(names[i]);
            if (stop == null)
            {
                if (!AnsiConsole.Confirm("站点“" + Markup.Escape(names[i]) + "”不存在，新建吗？"))
                {
                    return null;
                }

                // 新建的站点先不填经纬度，之后可以在站点管理里修改。
                stopIds[i] = service.Database.AddStop(names[i], 0, 0);
            }
            else
            {
                stopIds[i] = stop.Id;
            }
        }

        return stopIds;
    }

    /// <summary>
    /// 让管理员逐段输入相邻两站之间的预估时间。
    /// </summary>
    /// <param name="service">公交服务。</param>
    /// <param name="stopIds">线路依次经过的站点编号。</param>
    /// <returns>站间分钟数数组；输入不合法时返回 null。</returns>
    private static int[]? AskMinutes(TransitService service, int[] stopIds)
    {
        // 录入站点后内存里的站名表可能过时了，先刷新，下面才能显示新站的名字。
        service.Reload();

        int[] minutes = new int[stopIds.Length - 1];
        for (int i = 0; i < minutes.Length; i++)
        {
            string from = Markup.Escape(service.GetStopName(stopIds[i]));
            string to = Markup.Escape(service.GetStopName(stopIds[i + 1]));
            minutes[i] = AnsiConsole.Ask<int>(from + " → " + to + " 预估分钟数：");
            if (minutes[i] <= 0)
            {
                Ui.Error("站间时间必须大于 0。");
                return null;
            }
        }

        return minutes;
    }

    // ---------------------------------------------------------------- 站点

    /// <summary>
    /// 站点管理菜单。
    /// </summary>
    /// <param name="service">公交服务。</param>
    private static void ManageStops(TransitService service)
    {
        while (true)
        {
            Ui.Title("站点管理");
            string choice = Ui.Menu("请选择操作", new string[] { "新增站点", "修改站点", "删除站点", "查看全部站点", "返回" });
            if (choice == "返回")
            {
                return;
            }

            try
            {
                if (choice == "新增站点")
                {
                    string name = Ui.AskText("站名：").Trim();
                    double latitude = AnsiConsole.Ask("纬度：", 0.0);
                    double longitude = AnsiConsole.Ask("经度：", 0.0);
                    service.Database.AddStop(name, latitude, longitude);
                    Ui.Success("站点“" + name + "”已保存。");
                }
                else if (choice == "修改站点")
                {
                    EditStop(service);
                }
                else if (choice == "删除站点")
                {
                    Stop? stop = Ui.PickStop(service, "要删除的站点");
                    if (stop != null && AnsiConsole.Confirm("确定删除站点“" + Markup.Escape(stop.Name) + "”吗？", false))
                    {
                        service.Database.DeleteStop(stop.Id);
                        Ui.Success("站点已删除。");
                    }
                }
                else
                {
                    ShowStops(service);
                }
            }
            catch (InvalidOperationException ex)
            {
                Ui.Error(ex.Message);
            }

            service.Reload();
            Ui.Pause();
        }
    }

    /// <summary>
    /// 改：修改一个站点的站名和经纬度。
    /// </summary>
    /// <param name="service">公交服务。</param>
    private static void EditStop(TransitService service)
    {
        Stop? stop = Ui.PickStop(service, "要修改的站点");
        if (stop == null)
        {
            return;
        }

        string name = Ui.AskText("站名：", stop.Name).Trim();
        double latitude = AnsiConsole.Ask("纬度：", stop.Latitude);
        double longitude = AnsiConsole.Ask("经度：", stop.Longitude);

        // 改名时不能和别的站点重名。
        Stop? sameName = service.Database.FindStopByName(name);
        if (sameName != null && sameName.Id != stop.Id)
        {
            Ui.Error("站点“" + name + "”已存在。");
            return;
        }

        service.Database.UpdateStop(new Stop(stop.Id, name, latitude, longitude));
        Ui.Success("站点已修改。");
    }

    /// <summary>
    /// 查：用表格列出全部站点，以及经过每个站的线路数。
    /// </summary>
    /// <param name="service">公交服务。</param>
    private static void ShowStops(TransitService service)
    {
        Table table = new Table();
        table.Border = TableBorder.Rounded;
        table.AddColumn("编号");
        table.AddColumn("站名");
        table.AddColumn("纬度");
        table.AddColumn("经度");
        table.AddColumn("经过的线路数");

        for (int i = 0; i < service.Stops.Length; i++)
        {
            Stop stop = service.Stops[i];

            // 数一数有多少条线路经过这个站。
            int lineCount = 0;
            for (int l = 0; l < service.Lines.Length; l++)
            {
                if (Array.IndexOf(service.Lines[l].StopIds, stop.Id) >= 0)
                {
                    lineCount++;
                }
            }

            table.AddRow(
                stop.Id.ToString(),
                Markup.Escape(stop.Name),
                stop.Latitude.ToString("F3"),
                stop.Longitude.ToString("F3"),
                lineCount.ToString());
        }

        AnsiConsole.Write(table);
    }

    // ---------------------------------------------------------------- 用户

    /// <summary>
    /// 用户管理菜单。
    /// </summary>
    /// <param name="service">公交服务。</param>
    /// <param name="current">当前登录的管理员，不允许删除自己或取消自己的管理员身份。</param>
    private static void ManageUsers(TransitService service, UserAccount current)
    {
        while (true)
        {
            Ui.Title("用户管理");
            string choice = Ui.Menu("请选择操作", new string[] { "新增用户", "修改用户身份", "删除用户", "查看全部用户", "返回" });
            if (choice == "返回")
            {
                return;
            }

            try
            {
                if (choice == "新增用户")
                {
                    string name = Ui.AskText("用户名：").Trim();
                    string password = AnsiConsole.Prompt(new TextPrompt<string>("密码：").Secret());
                    bool isAdmin = AnsiConsole.Confirm("设为管理员吗？", false);
                    service.Database.AddUser(name, password, isAdmin ? UserRole.Admin : UserRole.User);
                    Ui.Success("用户“" + name + "”已创建。");
                }
                else if (choice == "修改用户身份")
                {
                    string? name = PickOtherUser(service, current);
                    if (name != null)
                    {
                        bool isAdmin = AnsiConsole.Confirm("设为管理员吗？（选否则为普通用户）", false);
                        service.Database.UpdateUserRole(name, isAdmin ? UserRole.Admin : UserRole.User);
                        Ui.Success("身份已修改。");
                    }
                }
                else if (choice == "删除用户")
                {
                    string? name = PickOtherUser(service, current);
                    if (name != null && AnsiConsole.Confirm("确定删除用户“" + Markup.Escape(name) + "”吗？", false))
                    {
                        service.Database.DeleteUser(name);
                        Ui.Success("用户已删除。");
                    }
                }
                else
                {
                    ShowUsers(service);
                }
            }
            catch (InvalidOperationException ex)
            {
                Ui.Error(ex.Message);
            }

            Ui.Pause();
        }
    }

    /// <summary>
    /// 让管理员从“除自己以外的用户”里选一个。
    /// </summary>
    /// <param name="service">公交服务。</param>
    /// <param name="current">当前登录的管理员。</param>
    /// <returns>选中的用户名；没有别的用户时返回 null。</returns>
    private static string? PickOtherUser(TransitService service, UserAccount current)
    {
        List<UserAccount> users = service.Database.GetUsers();
        List<string> names = new List<string>();
        for (int i = 0; i < users.Count; i++)
        {
            if (users[i].Name != current.Name)
            {
                names.Add(users[i].Name);
            }
        }

        if (names.Count == 0)
        {
            Ui.Error("除了你自己，没有别的用户。");
            return null;
        }

        return Ui.Menu("选择用户", names.ToArray());
    }

    /// <summary>
    /// 查：用表格列出全部用户。
    /// </summary>
    /// <param name="service">公交服务。</param>
    private static void ShowUsers(TransitService service)
    {
        Table table = new Table();
        table.Border = TableBorder.Rounded;
        table.AddColumn("用户名");
        table.AddColumn("身份");

        List<UserAccount> users = service.Database.GetUsers();
        for (int i = 0; i < users.Count; i++)
        {
            table.AddRow(
                Markup.Escape(users[i].Name),
                users[i].Role == UserRole.Admin ? "[yellow]管理员[/]" : "普通用户");
        }

        AnsiConsole.Write(table);
    }
}