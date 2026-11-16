using BusRoute.Core;
using BusRoute.Core.Model;

using Spectre.Console;

namespace BusRoute.Cli;

/// <summary>
/// 界面上反复用到的小功能：标题、菜单、提示、选择站点和线路。
/// </summary>
internal static class Ui
{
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
    /// 让用户输入一行文字。这里用系统自带的整行读取，而不是 Spectre.Console 的逐键读取，
    /// 因为逐键读取和中文输入法配合不好，会导致无法输入中文。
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

            // 输入流结束（例如被重定向）时 ReadLine 返回 null，当作空行处理。
            string text = (Console.ReadLine() ?? "").Trim();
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

        // 只有一个匹配，或者有完全同名的（排在第一个），就直接用它。
        if (matches.Count == 1 || matches[0].Name == keyword)
        {
            return matches[0];
        }

        SelectionPrompt<Stop> prompt = new SelectionPrompt<Stop>();
        prompt.Title = "找到多个站点，请选择" + label;
        prompt.PageSize = 15;
        prompt.Converter = StopToText;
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