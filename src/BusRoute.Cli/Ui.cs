using BusRoute.Core;
using BusRoute.Core.Model;

using Spectre.Console;

namespace BusRoute.Cli;

/// <summary>
/// 界面上反复用到的小功能：标题、菜单、提示、选择站点和线路。
/// </summary>
internal static class Ui
{
    /// <summary>选择站点时最多列出多少个候选。</summary>
    private const int MaxChoices = 40;

    /// <summary>
    /// 清屏并显示一个标题。
    /// </summary>
    /// <param name="text">标题文字。</param>
    public static void Title(string text)
    {
        AnsiConsole.Clear();
        AnsiConsole.Write(new Rule("[bold yellow]" + Markup.Escape(text) + "[/]"));
        AnsiConsole.WriteLine();
    }

    /// <summary>
    /// 在标题下面显示一个状态栏：当前数据库里有多少线路和站点。
    /// </summary>
    /// <param name="service">公交服务。</param>
    public static void StatusPanel(TransitService service)
    {
        Panel panel = new Panel(
            "线路 [bold cyan]" + service.Lines.Length + "[/] 条    " +
            "站点 [bold cyan]" + service.Stops.Length + "[/] 个    " +
            "[grey]同站换乘按等车 " + BusRoute.Core.Routing.StoredTravelTime.DefaultWaitMinutes + " 分钟计算[/]");
        panel.Border = BoxBorder.Rounded;
        panel.Expand = true;
        AnsiConsole.Write(panel);
        AnsiConsole.WriteLine();
    }

    /// <summary>
    /// 显示一个用上下键选择的菜单。
    /// </summary>
    /// <param name="title">菜单上方的提示。</param>
    /// <param name="choices">菜单项。</param>
    /// <returns>用户选中的菜单项文字。</returns>
    public static string Menu(string title, string[] choices)
    {
        SelectionPrompt<string> prompt = new SelectionPrompt<string>();
        prompt.Title = title;
        prompt.PageSize = 15;
        prompt.AddChoices(choices);
        return AnsiConsole.Prompt(prompt);
    }

    /// <summary>
    /// 显示一条红色的错误提示。
    /// </summary>
    /// <param name="message">提示内容。</param>
    public static void Error(string message)
    {
        AnsiConsole.MarkupLine("[red]" + Markup.Escape(message) + "[/]");
    }

    /// <summary>
    /// 显示一条绿色的成功提示。
    /// </summary>
    /// <param name="message">提示内容。</param>
    public static void Success(string message)
    {
        AnsiConsole.MarkupLine("[green]" + Markup.Escape(message) + "[/]");
    }

    /// <summary>
    /// 等用户按回车再继续，让他有时间看结果。
    /// </summary>
    public static void Pause()
    {
        AnsiConsole.MarkupLine("[grey]按回车继续……[/]");
        Console.ReadLine();
    }

    /// <summary>
    /// 让用户输入一行文字，支持中文。
    /// </summary>
    /// <param name="label">提示文字。</param>
    /// <param name="defaultValue">直接回车时使用的默认值；为 null 表示必须输入内容。</param>
    /// <returns>用户输入的文字（去掉了首尾空格），或者默认值。</returns>
    public static string AskText(string label, string? defaultValue = null)
    {
        while (true)
        {
            AnsiConsole.Markup(Markup.Escape(label));
            if (defaultValue != null)
            {
                AnsiConsole.Markup("[grey](" + Markup.Escape(defaultValue) + ")[/] ");
            }

            string text = ReadLine().Trim();
            if (text.Length > 0)
            {
                return text;
            }

            if (defaultValue != null)
            {
                return defaultValue;
            }

            Error("不能为空，请重新输入。");
        }
    }

    /// <summary>
    /// 读一行键盘输入，自己处理退格。
    /// 不用系统自带的整行读取，是因为它退格时每个字只擦一格，而汉字占两格，会留下半个字的残影。
    /// </summary>
    /// <returns>用户输入的一行文字，不含回车。</returns>
    private static string ReadLine()
    {
        // 输入不是来自键盘（例如被重定向到文件）时不能逐键读，退回到整行读取。
        if (Console.IsInputRedirected)
        {
            return Console.ReadLine() ?? "";
        }

        // 已输入的字，一个元素是一个字。少数生僻字由两个 char 组成，所以元素用 string。
        List<string> typed = new List<string>();

        while (true)
        {
            // 参数 true 表示按键不自动显示，由下面的代码决定显示什么。
            ConsoleKeyInfo key = Console.ReadKey(true);

            if (key.Key == ConsoleKey.Enter)
            {
                Console.WriteLine();
                break;
            }

            if (key.Key == ConsoleKey.Backspace)
            {
                if (typed.Count > 0)
                {
                    string last = typed[typed.Count - 1];
                    typed.RemoveAt(typed.Count - 1);

                    // 这个字占几格就擦几格：光标退一格、写一个空格盖住、再退回来。
                    int width = GetCellWidth(last);
                    for (int i = 0; i < width; i++)
                    {
                        Console.Write("\b \b");
                    }
                }

                continue;
            }

            // 方向键、功能键等没有对应的可显示字符，忽略。
            char c = key.KeyChar;
            if (c == '\0' || char.IsControl(c))
            {
                continue;
            }

            string element = c.ToString();

            // 由两个 char 组成的字：再读一个 char 拼起来。
            if (char.IsHighSurrogate(c))
            {
                element += Console.ReadKey(true).KeyChar;
            }

            typed.Add(element);
            Console.Write(element);
        }

        return string.Concat(typed);
    }

    /// <summary>
    /// 一个字在终端里占几格：汉字、全角符号等占两格，其余占一格。
    /// </summary>
    /// <param name="element">一个字。</param>
    /// <returns>1 或 2。</returns>
    private static int GetCellWidth(string element)
    {
        int code = char.ConvertToUtf32(element, 0);

        // 下面是 Unicode 里“宽字符”的主要区段。
        bool wide = (code >= 0x1100 && code <= 0x115F) // 韩文字母
            || (code >= 0x2E80 && code <= 0xA4CF) // 中日韩部首、标点、假名、汉字
            || (code >= 0xAC00 && code <= 0xD7A3) // 韩文音节
            || (code >= 0xF900 && code <= 0xFAFF) // 兼容汉字
            || (code >= 0xFE30 && code <= 0xFE4F) // 竖排标点
            || (code >= 0xFF00 && code <= 0xFF60) // 全角字母和标点
            || (code >= 0xFFE0 && code <= 0xFFE6) // 全角货币符号
            || code >= 0x20000; // 扩展区汉字

        return wide ? 2 : 1;
    }

    /// <summary>
    /// 让用户选一个站点：先输入关键字，匹配到多个时再从列表里选。
    /// </summary>
    /// <param name="service">公交服务。</param>
    /// <param name="label">提示文字，例如“起点站”。</param>
    /// <returns>选中的站点；没有匹配的站点时返回 null。</returns>
    public static Stop? PickStop(TransitService service, string label)
    {
        string keyword = AskText(label + "（输入站名或其中几个字）：").Trim();
        List<Stop> matches = service.FindStops(keyword);

        if (matches.Count == 0)
        {
            Error("没有找到包含“" + keyword + "”的站点。");
            return null;
        }

        // 只有一个匹配才直接用它。有多个时一律让用户选：
        // 完全同名的排在第一个，直接回车就是它，同时也能看到名字相近的其他站。
        if (matches.Count == 1)
        {
            ShowPicked(label, matches[0]);
            return matches[0];
        }

        // 匹配太多时只列出最相关的一部分，提示用户多输入几个字。
        string title = "找到 " + matches.Count + " 个站点，请选择" + label;
        if (matches.Count > MaxChoices)
        {
            title += "（只列出前 " + MaxChoices + " 个，没有想要的请多输入几个字）";
            matches = matches.GetRange(0, MaxChoices);
        }

        SelectionPrompt<Stop> prompt = new SelectionPrompt<Stop>();
        prompt.Title = title;
        prompt.PageSize = 15;
        prompt.Converter = StopToText;
        prompt.AddChoices(matches);
        Stop picked = AnsiConsole.Prompt(prompt);
        ShowPicked(label, picked);
        return picked;
    }

    /// <summary>
    /// 显示最终选定的站点。输入的可能只是站名里的几个字，这里把完整站名告诉用户。
    /// </summary>
    /// <param name="label">提示文字，例如“起点站”。</param>
    /// <param name="stop">选定的站点。</param>
    private static void ShowPicked(string label, Stop stop)
    {
        AnsiConsole.MarkupLine("  [green]✓[/] " + label + "：[bold green]" + Markup.Escape(stop.Name) + "[/]");
    }

    /// <summary>
    /// 让用户选一条线路：先输入关键字，匹配到多条时再从列表里选。
    /// </summary>
    /// <param name="service">公交服务。</param>
    /// <returns>选中的线路；没有匹配的线路时返回 null。</returns>
    public static Line? PickLineByKeyword(TransitService service)
    {
        string keyword = AskText("线路名（输入名字或其中几个字，如 D1）：");
        List<Line> matches = service.FindLines(keyword);

        if (matches.Count == 0)
        {
            Error("没有找到名字里包含“" + keyword + "”的线路。");
            return null;
        }

        if (matches.Count == 1)
        {
            return matches[0];
        }

        string title = "找到 " + matches.Count + " 条线路，请选择";
        if (matches.Count > MaxChoices)
        {
            title += "（只列出前 " + MaxChoices + " 条，没有想要的请多输入几个字）";
            matches = matches.GetRange(0, MaxChoices);
        }

        SelectionPrompt<Line> prompt = new SelectionPrompt<Line>();
        prompt.Title = title;
        prompt.PageSize = 15;
        prompt.Converter = LineToText;
        prompt.AddChoices(matches);
        return AnsiConsole.Prompt(prompt);
    }

    /// <summary>
    /// 让用户从所有线路里选一条。
    /// </summary>
    /// <param name="service">公交服务。</param>
    /// <param name="title">提示文字。</param>
    /// <returns>选中的线路；一条线路都没有时返回 null。</returns>
    public static Line? PickLine(TransitService service, string title)
    {
        if (service.Lines.Length == 0)
        {
            Error("还没有任何线路。");
            return null;
        }

        SelectionPrompt<Line> prompt = new SelectionPrompt<Line>();
        prompt.Title = title;
        prompt.PageSize = 15;
        prompt.Converter = LineToText;
        prompt.AddChoices(service.Lines);
        return AnsiConsole.Prompt(prompt);
    }

    /// <summary>
    /// 把一串站点编号连成“甲 → 乙 → 丙”的文字。
    /// </summary>
    /// <param name="service">公交服务，用来由编号查站名。</param>
    /// <param name="stopIds">站点编号。</param>
    /// <returns>连好的文字，已做转义，可以直接交给 Spectre.Console 显示。</returns>
    public static string JoinStopNames(TransitService service, IList<int> stopIds)
    {
        string text = "";
        for (int i = 0; i < stopIds.Count; i++)
        {
            if (i > 0)
            {
                text += " → ";
            }

            text += service.GetStopName(stopIds[i]);
        }

        return Markup.Escape(text);
    }

    /// <summary>
    /// 检查时间是不是“时:分”格式，例如 06:00。
    /// </summary>
    /// <param name="text">要检查的文字。</param>
    /// <returns>格式正确返回 true。</returns>
    public static bool IsValidTime(string text)
    {
        return TimeOnly.TryParseExact(text, "HH:mm", out _);
    }

    /// <summary>
    /// 反复询问，直到用户输入一个格式正确的时间。
    /// </summary>
    /// <param name="label">提示文字。</param>
    /// <param name="defaultValue">直接回车时使用的默认值。</param>
    /// <returns>格式为“时:分”的时间。</returns>
    public static string AskTime(string label, string defaultValue)
    {
        while (true)
        {
            string text = AskText(label + "（格式 06:00）：", defaultValue).Trim();
            if (IsValidTime(text))
            {
                return text;
            }

            Error("时间格式不对，请按 06:00 这样输入。");
        }
    }

    /// <summary>
    /// 站点在选择列表里显示的文字。
    /// </summary>
    /// <param name="stop">站点。</param>
    /// <returns>站名。</returns>
    private static string StopToText(Stop stop)
    {
        return Markup.Escape(stop.Name);
    }

    /// <summary>
    /// 线路在选择列表里显示的文字。
    /// </summary>
    /// <param name="line">线路。</param>
    /// <returns>线路名和站数。</returns>
    private static string LineToText(Line line)
    {
        return Markup.Escape(line.Name + "（" + line.StopIds.Length + " 站）");
    }
}