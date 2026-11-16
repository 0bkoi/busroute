using Avalonia.Controls;

namespace BusRoute.Gui.Views;

/// <summary>
/// 主窗口。界面布局写在 MainWindow.axaml 里。
/// </summary>
public partial class MainWindow : Window
{
    /// <summary>
    /// 创建主窗口并加载界面布局。
    /// </summary>
    public MainWindow()
    {
        InitializeComponent();
    }
}