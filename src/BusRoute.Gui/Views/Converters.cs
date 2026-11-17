using System;

using Avalonia.Data.Converters;

namespace BusRoute.Gui.Views;

/// <summary>
/// 界面绑定里用到的小换算。
/// </summary>
public static class Converters
{
    /// <summary>窗口高度 → 设置面板内容的最大高度：减去面板上下的边距和标题行，窗口再矮也至少留 120。</summary>
    public static readonly IValueConverter MinusPanelMargin =
        new FuncValueConverter<double, double>(height => Math.Max(height - 110, 120));
}