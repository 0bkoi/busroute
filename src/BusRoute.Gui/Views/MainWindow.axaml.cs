using System;

using Avalonia;
using Avalonia.Controls;

using BusRoute.Gui.ViewModels;

namespace BusRoute.Gui.Views;

/// <summary>
/// 主窗口。界面布局写在 MainWindow.axaml 里，这里只放布局文件里写不了的几件小事。
/// </summary>
public partial class MainWindow : Window
{
    /// <summary>
    /// 创建主窗口并加载界面布局。
    /// </summary>
    public MainWindow()
    {
        InitializeComponent();

        // 面板的位置或大小一变（比如查出结果后变高了），就告诉地图：
        // 地图要在这块区域后面画毛玻璃，对准路线时也要避开左边的查询面板。
        SidePanel.PropertyChanged += (sender, change) =>
        {
            if (change.Property == BoundsProperty)
            {
                Map.PanelArea = SidePanel.Bounds;
            }
        };
        SettingsPanel.PropertyChanged += (sender, change) =>
        {
            if (change.Property == BoundsProperty)
            {
                Map.SettingsArea = SettingsPanel.Bounds;
            }
        };

        // 在地图上点了一个站点：跳到“站点”页看它。
        Map.StopClicked += stopId =>
        {
            if (DataContext is MainViewModel viewModel)
            {
                viewModel.ShowStopCommand.Execute(stopId);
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

    /// <summary>
    /// “线路”页搜索框的下拉列表关闭时调用：框里的文字正好是一条线路的名字（刚从列表里选的）就显示它。
    /// </summary>
    /// <param name="sender">触发事件的输入框。</param>
    /// <param name="e">事件参数，用不到。</param>
    private void OnLinePicked(object? sender, EventArgs e)
    {
        if (DataContext is MainViewModel viewModel)
        {
            viewModel.PickLine(true);
        }
    }

    /// <summary>
    /// “站点”页搜索框的下拉列表关闭时调用：框里的文字正好是一个站名就显示它。
    /// </summary>
    /// <param name="sender">触发事件的输入框。</param>
    /// <param name="e">事件参数，用不到。</param>
    private void OnStopSearchPicked(object? sender, EventArgs e)
    {
        if (DataContext is MainViewModel viewModel)
        {
            viewModel.PickStop(true);
        }
    }
}