using System;

using Avalonia;
using Avalonia.Controls;

using BusRoute.Gui.ViewModels;

namespace BusRoute.Gui.Views;

/// <summary>
/// 主窗口。界面布局写在 MainWindow.axaml 里，这里只放布局文件里写不了的两件小事。
/// </summary>
public partial class MainWindow : Window
{
    /// <summary>
    /// 创建主窗口并加载界面布局。
    /// </summary>
    public MainWindow()
    {
        InitializeComponent();

        // 查询面板的位置或大小一变（比如查出结果后变高了），就告诉地图：
        // 地图要在这块区域后面画毛玻璃，对准路线时也要避开它。
        SidePanel.PropertyChanged += (sender, change) =>
        {
            if (change.Property == BoundsProperty)
            {
                Map.PanelArea = SidePanel.Bounds;
            }
        };
    }

    /// <summary>
    /// 输入框的下拉列表关闭时调用：用户刚从列表里选了一个站，两个站都填好了就直接查询。
    /// </summary>
    /// <param name="sender">触发事件的输入框。</param>
    /// <param name="e">事件参数，用不到。</param>
    private void OnStopPicked(object? sender, EventArgs e)
    {
        if (DataContext is MainViewModel viewModel)
        {
            viewModel.SearchIfReady();
        }
    }
}