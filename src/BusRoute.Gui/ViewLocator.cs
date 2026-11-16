using System;
using System.Diagnostics.CodeAnalysis;

using Avalonia.Controls;
using Avalonia.Controls.Templates;

using BusRoute.Gui.ViewModels;

namespace BusRoute.Gui;

/// <summary>
/// 视图定位器：根据视图模型的类名找到对应的界面（XxxViewModel 对应 XxxView）。
/// </summary>
[RequiresUnreferencedCode(
    "Default implementation of ViewLocator involves reflection which may be trimmed away.",
    Url = "https://docs.avaloniaui.net/docs/concepts/view-locator")]
public class ViewLocator : IDataTemplate
{
    /// <summary>
    /// 为给定的视图模型创建对应的界面控件。
    /// </summary>
    /// <param name="param">视图模型对象。</param>
    /// <returns>对应的界面控件；找不到时返回一段提示文字，参数为空时返回 null。</returns>
    public Control? Build(object? param)
    {
        if (param is null)
            return null;

        var name = param.GetType().FullName!.Replace("ViewModel", "View", StringComparison.Ordinal);
        var type = Type.GetType(name);

        if (type != null)
        {
            return (Control)Activator.CreateInstance(type)!;
        }

        return new TextBlock { Text = "Not Found: " + name };
    }

    /// <summary>
    /// 判断这个定位器能否处理给定的数据。
    /// </summary>
    /// <param name="data">待判断的数据对象。</param>
    /// <returns>数据是视图模型时返回 true。</returns>
    public bool Match(object? data)
    {
        return data is ViewModelBase;
    }
}