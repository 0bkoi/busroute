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
            string choice = Ui.Menu("请选择功能", new string[] { "路线查询", "车次查询", "查看全部线路", "退出登录" });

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
            string keyword = AnsiConsole.Ask<string>("线路名（如 D1）：").Trim();
            ShowLines(service, keyword);
        }
        else if (choice == "查看全部线路")
        {
            ShowLines(service, "");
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

        // 三、不同策略可能算出同一个方案，相同的合并在一起显示。
        bool[] shown = new bool[plans.Length];
        int number = 1;
        for (int i = 0; i < plans.Length; i++)
        {
            if (shown[i])
            {
                continue;
            }

            string label = StrategyNames[i];
            for (int j = i + 1; j < plans.Length; j++)
            {
                if (IsSamePlan(plans[i]!, plans[j]!))
                {
                    label += " / " + StrategyNames[j];
                    shown[j] = true;
                }
            }

            PrintPlan(service, number, label, plans[i]!);
            number++;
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
    /// 显示一个乘车方案。
    /// </summary>
    /// <param name="service">公交服务。</param>
    /// <param name="number">方案序号。</param>
    /// <param name="label">方案的标签，例如“时间最短”。</param>
    /// <param name="plan">乘车方案。</param>
    private static void PrintPlan(TransitService service, int number, string label, Itinerary plan)
    {
        AnsiConsole.WriteLine();
        AnsiConsole.MarkupLine(
            "[bold yellow]方案 " + number + "：" + label + "[/]  预估 [bold]" + plan.TotalMinutes + "[/] 分钟" +
            "（乘车 " + plan.RideMinutes + " + 等车 " + plan.WaitMinutes + "），" +
            "换乘 " + plan.TransferCount + " 次，共 " + plan.StopCount + " 站");

        for (int i = 0; i < plan.Segments.Count; i++)
        {
            RideSegment segment = plan.Segments[i];
            string boardAt = Markup.Escape(service.GetStopName(segment.StopIds[0]));
            string action = i == 0 ? "在 " + boardAt + " 乘坐" : "在 " + boardAt + " 换乘";

            // 题目要求：提示首末班车时间。
            AnsiConsole.MarkupLine(
                "  " + (i + 1) + ". " + action + " [bold cyan]" + Markup.Escape(segment.Line.Name) + "[/]" +
                "（首班 " + segment.Line.FirstBus + "，末班 " + segment.Line.LastBus + "），" +
                "坐 " + (segment.StopIds.Count - 1) + " 站，约 " + segment.Minutes + " 分钟");
            AnsiConsole.MarkupLine("     [grey]" + Ui.JoinStopNames(service, segment.StopIds) + "[/]");
        }
    }
}