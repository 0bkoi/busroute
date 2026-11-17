using BusRoute.Core;
using BusRoute.Core.Model;
using BusRoute.Core.Routing;

using Spectre.Console;

namespace BusRoute.Cli;

/// <summary>
/// 查询功能：路线查询、车次查询、站点查询。普通用户和管理员都能用。
/// </summary>
internal static class QueryMenu
{
    /// <summary>步行上限（米）：换乘时、以及起点终点和车站之间，每一段最多走多远。在“步行设置”里改。</summary>
    private static int _maxWalkMeters = RouteOptions.DefaultMaxWalkMeters;

    /// <summary>
    /// 普通用户的主菜单。
    /// </summary>
    /// <param name="service">公交服务。</param>
    /// <param name="user">当前登录的用户。</param>
    public static void Run(TransitService service, UserAccount user)
    {
        while (true)
        {
            Ui.Title("普通用户：" + user.Name);
            Ui.StatusPanel(service);
            string choice = Ui.Menu("请选择功能", new string[] { "路线查询", "车次查询", "站点查询", "步行设置", "退出登录" });

            if (choice == "退出登录")
            {
                return;
            }

            RunQueryChoice(service, choice);
        }
    }

    /// <summary>
    /// 执行一项查询功能。管理员菜单里的查询项也调用它。
    /// </summary>
    /// <param name="service">公交服务。</param>
    /// <param name="choice">菜单项文字。</param>
    public static void RunQueryChoice(TransitService service, string choice)
    {
        if (choice == "路线查询")
        {
            Stop? from = Ui.PickStop(service, "起点站");
            Stop? to = from == null ? null : Ui.PickStop(service, "终点站");
            if (from != null && to != null)
            {
                ShowRoutes(service, from, to);
            }
        }
        else if (choice == "车次查询")
        {
            // 先按关键字找出候选线路，有多条时让用户从列表里选一条，再显示它的全部站点。
            Line? line = Ui.PickLineByKeyword(service);
            if (line != null)
            {
                ShowLineDetail(service, line);
            }
        }
        else if (choice == "站点查询")
        {
            Stop? stop = Ui.PickStop(service, "站点");
            if (stop != null)
            {
                ShowStopDetail(service, stop);
            }
        }
        else if (choice == "步行设置")
        {
            AnsiConsole.MarkupLine("换乘时、以及起点终点和车站之间，每一段最多走多少米。0 表示只能在同一个站换乘。");
            int meters = AnsiConsole.Prompt(
                new TextPrompt<int>("步行上限（0 到 " + TransitGraph.MaxWalkEdgeMeters + " 米）：")
                    .DefaultValue(_maxWalkMeters)
                    .Validate(value => value >= 0 && value <= TransitGraph.MaxWalkEdgeMeters
                        ? ValidationResult.Success()
                        : ValidationResult.Error("请输入 0 到 " + TransitGraph.MaxWalkEdgeMeters + " 之间的数。")));
            _maxWalkMeters = meters;
            Ui.Success("步行上限已设为 " + meters + " 米。");
        }

        Ui.Pause();
    }

    /// <summary>
    /// 显示两站之间的乘车方案：先列出直达线路，再给出三种策略的方案。
    /// </summary>
    /// <param name="service">公交服务。</param>
    /// <param name="from">起点站。</param>
    /// <param name="to">终点站。</param>
    /// <returns>找到了至少一个方案返回 true。</returns>
    public static bool ShowRoutes(TransitService service, Stop from, Stop to)
    {
        if (from.Id == to.Id)
        {
            Ui.Error("起点和终点是同一个站。");
            return false;
        }

        AnsiConsole.WriteLine();
        AnsiConsole.Write(new Rule("[bold]" + Markup.Escape(from.Name + " → " + to.Name) + "[/]").LeftJustified());

        // 一、直达线路。
        List<Line> direct = service.FindDirectLines(from.Id, to.Id);
        if (direct.Count == 0)
        {
            AnsiConsole.MarkupLine("[yellow]没有直达线路，下面是换乘方案。[/]");
        }
        else
        {
            string names = "";
            for (int i = 0; i < direct.Count; i++)
            {
                names += (i > 0 ? "、" : "") + direct[i].Name;
            }

            AnsiConsole.MarkupLine("直达线路：[green]" + Markup.Escape(names) + "[/]");
        }

        // 二、三种策略各算一个方案，相同的已经合并。
        List<PlanOption> options = service.PlanAll(Endpoint.AtStop(from.Id), Endpoint.AtStop(to.Id), new RouteOptions { MaxWalkMeters = _maxWalkMeters });
        if (options.Count == 0)
        {
            // 题目要求：无法匹配到公交路线时给出提示。
            Ui.Error("这两个站之间没有可以到达的公交路线。");
            return false;
        }

        List<Itinerary> distinctPlans = new List<Itinerary>();
        List<string> labels = new List<string>();
        for (int i = 0; i < options.Count; i++)
        {
            distinctPlans.Add(options[i].Itinerary);
            labels.Add(options[i].Label);
        }

        // 三、先用一张表把各方案并排比较，再逐个显示详细的乘车步骤。
        PrintComparison(distinctPlans, labels);
        for (int i = 0; i < distinctPlans.Count; i++)
        {
            PrintPlan(service, i + 1, labels[i], distinctPlans[i], from.Name, to.Name);
        }

        return true;
    }

    /// <summary>
    /// 显示名字里包含关键字的线路，以及每条线路从起点到终点的所有站点。
    /// </summary>
    /// <param name="service">公交服务。</param>
    /// <param name="keyword">线路名关键字；空字符串表示全部线路。</param>
    /// <returns>找到了至少一条线路返回 true。</returns>
    public static bool ShowLines(TransitService service, string keyword)
    {
        List<Line> lines = service.FindLines(keyword);
        if (lines.Count == 0)
        {
            Ui.Error("没有找到名字里包含“" + keyword + "”的线路。");
            return false;
        }

        Table table = new Table();
        table.Border = TableBorder.Rounded;
        table.AddColumn("线路");
        table.AddColumn("首班");
        table.AddColumn("末班");
        table.AddColumn("全程");
        table.AddColumn("途经站点（括号内为到下一站的分钟数）");

        for (int i = 0; i < lines.Count; i++)
        {
            Line line = lines[i];

            // 把站点和站间时间拼成“甲 (3) → 乙 (4) → 丙”。
            string stops = "";
            int total = 0;
            for (int p = 0; p < line.StopIds.Length; p++)
            {
                stops += service.GetStopName(line.StopIds[p]);
                if (p < line.MinutesToNext.Length)
                {
                    stops += " (" + line.MinutesToNext[p] + ") → ";
                    total += line.MinutesToNext[p];
                }
            }

            table.AddRow(
                "[bold cyan]" + Markup.Escape(line.Name) + "[/]",
                line.FirstBus,
                line.LastBus,
                total + " 分钟",
                Markup.Escape(stops));
        }

        AnsiConsole.Write(table);
        return true;
    }

    /// <summary>
    /// 显示一条线路的详细信息：首末班时间，以及从起点到终点的每一站和站间时间。
    /// </summary>
    /// <param name="service">公交服务。</param>
    /// <param name="line">线路。</param>
    public static void ShowLineDetail(TransitService service, Line line)
    {
        Table table = new Table();
        table.Border = TableBorder.Simple;
        table.AddColumn(new TableColumn("序号").RightAligned());
        table.AddColumn("站名");
        table.AddColumn(new TableColumn("到下一站").RightAligned());
        table.AddColumn(new TableColumn("累计").RightAligned());

        // elapsed 是从起点站到当前站累计的分钟数。
        int elapsed = 0;
        for (int p = 0; p < line.StopIds.Length; p++)
        {
            string toNext = p < line.MinutesToNext.Length ? line.MinutesToNext[p] + " 分钟" : "[grey]终点[/]";
            table.AddRow(
                (p + 1).ToString(),
                Markup.Escape(service.GetStopName(line.StopIds[p])),
                toNext,
                elapsed + " 分钟");

            if (p < line.MinutesToNext.Length)
            {
                elapsed += line.MinutesToNext[p];
            }
        }

        Panel panel = new Panel(table);
        panel.Header = new PanelHeader(
            " [bold cyan]" + Markup.Escape(line.Name) + "[/]  首班 " + line.FirstBus + "  末班 " + line.LastBus +
            "  共 " + line.StopIds.Length + " 站  全程约 " + elapsed + " 分钟 ");
        panel.Border = BoxBorder.Rounded;
        AnsiConsole.WriteLine();
        AnsiConsole.Write(panel);
    }

    /// <summary>
    /// 显示经过某个站点的所有线路。
    /// </summary>
    /// <param name="service">公交服务。</param>
    /// <param name="stop">站点。</param>
    public static void ShowStopDetail(TransitService service, Stop stop)
    {
        Table table = new Table();
        table.Border = TableBorder.Rounded;
        table.AddColumn("线路");
        table.AddColumn("开往");
        table.AddColumn("首班");
        table.AddColumn("末班");
        table.AddColumn(new TableColumn("本站是第几站").RightAligned());

        int count = 0;
        for (int l = 0; l < service.Lines.Length; l++)
        {
            Line line = service.Lines[l];

            // 在这条线路的站点序列里找这个站。
            int position = Array.IndexOf(line.StopIds, stop.Id);
            if (position < 0)
            {
                continue;
            }

            int lastStopId = line.StopIds[line.StopIds.Length - 1];
            table.AddRow(
                "[bold cyan]" + Markup.Escape(line.Name) + "[/]",
                position == line.StopIds.Length - 1 ? "[grey]本站是终点[/]" : Markup.Escape(service.GetStopName(lastStopId)),
                line.FirstBus,
                line.LastBus,
                (position + 1) + " / " + line.StopIds.Length);
            count++;
        }

        AnsiConsole.WriteLine();
        AnsiConsole.MarkupLine("经过 [bold]" + Markup.Escape(stop.Name) + "[/] 的线路共 [bold cyan]" + count + "[/] 条：");
        AnsiConsole.Write(table);
    }

    /// <summary>
    /// 用一张表并排比较各个方案的耗时、换乘次数和站数，每一列最好的数值标成绿色。
    /// </summary>
    /// <param name="plans">互不相同的方案。</param>
    /// <param name="labels">每个方案的标签，和 plans 一一对应。</param>
    private static void PrintComparison(List<Itinerary> plans, List<string> labels)
    {
        // 先找出每一列的最小值，用来标绿。
        int bestMinutes = int.MaxValue;
        int bestTransfers = int.MaxValue;
        int bestStops = int.MaxValue;
        for (int i = 0; i < plans.Count; i++)
        {
            bestMinutes = Math.Min(bestMinutes, plans[i].TotalMinutes);
            bestTransfers = Math.Min(bestTransfers, plans[i].TransferCount);
            bestStops = Math.Min(bestStops, plans[i].StopCount);
        }

        Table table = new Table();
        table.Border = TableBorder.Rounded;
        table.AddColumn("方案");
        table.AddColumn("特点");
        table.AddColumn(new TableColumn("预估总耗时").RightAligned());
        table.AddColumn(new TableColumn("乘车").RightAligned());
        table.AddColumn(new TableColumn("等车").RightAligned());
        table.AddColumn(new TableColumn("步行").RightAligned());
        table.AddColumn(new TableColumn("换乘").RightAligned());
        table.AddColumn(new TableColumn("站数").RightAligned());

        for (int i = 0; i < plans.Count; i++)
        {
            Itinerary plan = plans[i];
            table.AddRow(
                "方案 " + (i + 1),
                "[yellow]" + labels[i] + "[/]",
                Highlight(plan.TotalMinutes + " 分钟", plan.TotalMinutes == bestMinutes),
                plan.RideMinutes + " 分钟",
                plan.WaitMinutes + " 分钟",
                plan.WalkMeters + " 米",
                Highlight(plan.TransferCount + " 次", plan.TransferCount == bestTransfers),
                Highlight(plan.StopCount + " 站", plan.StopCount == bestStops));
        }

        AnsiConsole.WriteLine();
        AnsiConsole.Write(table);
    }

    /// <summary>
    /// 需要强调时把文字标成加粗的绿色。
    /// </summary>
    /// <param name="text">文字。</param>
    /// <param name="best">是否强调。</param>
    /// <returns>带颜色标记的文字。</returns>
    private static string Highlight(string text, bool best)
    {
        return best ? "[bold green]" + text + "[/]" : text;
    }

    /// <summary>
    /// 用一个带边框的面板显示一个出行方案：每一段乘车、每一段步行是树的一个分支，乘车分支下面列出途经的站点。
    /// </summary>
    /// <param name="service">公交服务。</param>
    /// <param name="number">方案序号。</param>
    /// <param name="label">方案的标签，例如“时间最短”。</param>
    /// <param name="plan">出行方案。</param>
    /// <param name="fromName">起点站名。</param>
    /// <param name="toName">终点站名。</param>
    private static void PrintPlan(TransitService service, int number, string label, Itinerary plan, string fromName, string toName)
    {
        Tree tree = new Tree("[green]●[/] 从 [bold]" + Markup.Escape(fromName) + "[/] 出发");

        for (int i = 0; i < plan.Segments.Count; i++)
        {
            RideSegment segment = plan.Segments[i];
            string boardAt = Markup.Escape(service.GetStopName(segment.StopIds[0]));

            // 上车前要走一段：走到上车站。
            if (segment.WalkMetersBefore > 0)
            {
                tree.AddNode(WalkText(segment.WalkMetersBefore, segment.WalkMinutesBefore) + "到 [bold]" + boardAt + "[/]");
            }

            string action = i == 0 ? "乘坐" : "[yellow]在 " + boardAt + " 换乘[/]";

            // 题目要求：提示首末班车时间。
            TreeNode node = tree.AddNode(
                action + " [bold cyan]" + Markup.Escape(segment.Line.Name) + "[/]  " +
                "坐 " + (segment.StopIds.Count - 1) + " 站，约 " + segment.Minutes + " 分钟  " +
                "[grey]首班 " + segment.Line.FirstBus + "  末班 " + segment.Line.LastBus + "[/]");
            node.AddNode("[grey]" + Ui.JoinStopNames(service, segment.StopIds) + "[/]");
        }

        // 最后下车后还要走一段。
        if (plan.FinalWalkMeters > 0)
        {
            tree.AddNode(WalkText(plan.FinalWalkMeters, plan.FinalWalkMinutes) + "到终点");
        }

        tree.AddNode("[red]●[/] 到达 [bold]" + Markup.Escape(toName) + "[/]");

        Panel panel = new Panel(tree);
        panel.Header = new PanelHeader(
            " [bold yellow]方案 " + number + " · " + label + "[/]  预估 [bold]" + plan.TotalMinutes + "[/] 分钟 ");
        panel.Border = BoxBorder.Rounded;
        panel.Expand = true;
        AnsiConsole.Write(panel);
    }

    /// <summary>
    /// 一段步行的说明文字，例如“步行约 390 米（5 分钟）”。
    /// </summary>
    /// <param name="meters">米数。</param>
    /// <param name="minutes">分钟数。</param>
    /// <returns>带颜色标记的文字，末尾有一个空格。</returns>
    private static string WalkText(int meters, int minutes)
    {
        return "[blue]步行约 " + meters + " 米（" + minutes + " 分钟）[/] ";
    }
}