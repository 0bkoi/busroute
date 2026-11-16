using BusRoute.Core;
using BusRoute.Core.Model;
using BusRoute.Core.Routing;

using Spectre.Console;

namespace BusRoute.Cli;

/// <summary>
/// 查询功能：路线查询、车次查询、查看全部线路。普通用户和管理员都能用。
/// </summary>
internal static class QueryMenu
{
    /// <summary>三种策略，按显示顺序排列。</summary>
    private static readonly Strategy[] Strategies = new Strategy[]
    {
        Strategy.ShortestTime,
        Strategy.FewestTransfers,
        Strategy.FewestStops,
    };

    /// <summary>三种策略的中文名，和 <see cref="Strategies"/> 一一对应。</summary>
    private static readonly string[] StrategyNames = new string[] { "时间最短", "换乘最少", "站数最少" };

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
            string choice = Ui.Menu("请选择功能", new string[] { "路线查询", "车次查询", "站点查询", "查看全部线路", "退出登录" });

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
        else if (choice == "查看全部线路")
        {
            ShowLineSummary(service);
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

        // 二、三种策略各算一个方案。
        Itinerary?[] plans = new Itinerary?[Strategies.Length];
        for (int i = 0; i < Strategies.Length; i++)
        {
            plans[i] = service.Plan(from.Id, to.Id, Strategies[i]);
        }

        if (plans[0] == null)
        {
            // 题目要求：无法匹配到公交路线时给出提示。
            Ui.Error("这两个站之间没有可以到达的公交路线。");
            return false;
        }

        // 三、不同策略可能算出同一个方案，相同的合并成一个，标签写在一起。
        List<Itinerary> distinctPlans = new List<Itinerary>();
        List<string> labels = new List<string>();
        bool[] merged = new bool[plans.Length];
        for (int i = 0; i < plans.Length; i++)
        {
            if (merged[i])
            {
                continue;
            }

            string label = StrategyNames[i];
            for (int j = i + 1; j < plans.Length; j++)
            {
                if (IsSamePlan(plans[i]!, plans[j]!))
                {
                    label += " / " + StrategyNames[j];
                    merged[j] = true;
                }
            }

            distinctPlans.Add(plans[i]!);
            labels.Add(label);
        }

        // 四、先用一张表把各方案并排比较，再逐个显示详细的乘车步骤。
        PrintComparison(distinctPlans, labels);
        for (int i = 0; i < distinctPlans.Count; i++)
        {
            PrintPlan(service, i + 1, labels[i], distinctPlans[i]);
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
    /// 用一张简表列出全部线路（不列站点，线路很多时也看得过来）。
    /// </summary>
    /// <param name="service">公交服务。</param>
    public static void ShowLineSummary(TransitService service)
    {
        Table table = new Table();
        table.Border = TableBorder.Rounded;
        table.AddColumn("线路");
        table.AddColumn("起点站");
        table.AddColumn("终点站");
        table.AddColumn("首班");
        table.AddColumn("末班");
        table.AddColumn(new TableColumn("站数").RightAligned());

        for (int l = 0; l < service.Lines.Length; l++)
        {
            Line line = service.Lines[l];
            table.AddRow(
                "[bold cyan]" + Markup.Escape(line.Name) + "[/]",
                Markup.Escape(service.GetStopName(line.StopIds[0])),
                Markup.Escape(service.GetStopName(line.StopIds[line.StopIds.Length - 1])),
                line.FirstBus,
                line.LastBus,
                line.StopIds.Length.ToString());
        }

        AnsiConsole.Write(table);
        AnsiConsole.MarkupLine("共 [bold cyan]" + service.Lines.Length + "[/] 条线路。想看某条线路的站点，请用“车次查询”。");
    }

    /// <summary>
    /// 判断两个方案是不是同一个：段数相同，每段的线路和上下车站都相同。
    /// </summary>
    /// <param name="a">第一个方案。</param>
    /// <param name="b">第二个方案。</param>
    /// <returns>相同返回 true。</returns>
    private static bool IsSamePlan(Itinerary a, Itinerary b)
    {
        if (a.Segments.Count != b.Segments.Count)
        {
            return false;
        }

        for (int i = 0; i < a.Segments.Count; i++)
        {
            RideSegment x = a.Segments[i];
            RideSegment y = b.Segments[i];
            if (x.Line.Id != y.Line.Id
                || x.StopIds[0] != y.StopIds[0]
                || x.StopIds[x.StopIds.Count - 1] != y.StopIds[y.StopIds.Count - 1])
            {
                return false;
            }
        }

        return true;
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
    /// 用一个带边框的面板显示一个乘车方案：每一段乘车是树的一个分支，分支下面列出途经的站点。
    /// </summary>
    /// <param name="service">公交服务。</param>
    /// <param name="number">方案序号。</param>
    /// <param name="label">方案的标签，例如“时间最短”。</param>
    /// <param name="plan">乘车方案。</param>
    private static void PrintPlan(TransitService service, int number, string label, Itinerary plan)
    {
        string from = Markup.Escape(service.GetStopName(plan.Segments[0].StopIds[0]));
        RideSegment lastSegment = plan.Segments[plan.Segments.Count - 1];
        string to = Markup.Escape(service.GetStopName(lastSegment.StopIds[lastSegment.StopIds.Count - 1]));

        Tree tree = new Tree("[green]●[/] 从 [bold]" + from + "[/] 出发");

        for (int i = 0; i < plan.Segments.Count; i++)
        {
            RideSegment segment = plan.Segments[i];
            string boardAt = Markup.Escape(service.GetStopName(segment.StopIds[0]));
            string action = i == 0 ? "乘坐" : "[yellow]在 " + boardAt + " 换乘[/]";

            // 题目要求：提示首末班车时间。
            TreeNode node = tree.AddNode(
                action + " [bold cyan]" + Markup.Escape(segment.Line.Name) + "[/]  " +
                "坐 " + (segment.StopIds.Count - 1) + " 站，约 " + segment.Minutes + " 分钟  " +
                "[grey]首班 " + segment.Line.FirstBus + "  末班 " + segment.Line.LastBus + "[/]");
            node.AddNode("[grey]" + Ui.JoinStopNames(service, segment.StopIds) + "[/]");
        }

        tree.AddNode("[red]●[/] 到达 [bold]" + to + "[/]");

        Panel panel = new Panel(tree);
        panel.Header = new PanelHeader(
            " [bold yellow]方案 " + number + " · " + label + "[/]  预估 [bold]" + plan.TotalMinutes + "[/] 分钟 ");
        panel.Border = BoxBorder.Rounded;
        panel.Expand = true;
        AnsiConsole.Write(panel);
    }
}