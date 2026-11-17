using System;
using System.Collections.Generic;
using System.Linq;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

using BusRoute.Core.Model;

using BusRoute.Gui.ViewModels;

namespace BusRoute.Gui.Views;

/// <summary>
/// 主窗口。界面布局写在 MainWindow.axaml 里，这里只放布局文件里写不了的几件小事。
/// </summary>
public partial class MainWindow : Window
{
    /// <summary>定时检查有没有输入框在用的计时器，见构造函数里的说明。</summary>
    private readonly DispatcherTimer _caretTimer;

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
        // 右上角的按钮条和可以拖动的小窗口也一样：位置或大小一变，告诉地图。
        Toolbar.PropertyChanged += (sender, change) =>
        {
            if (change.Property == BoundsProperty)
            {
                UpdateGlassAreas();
            }
        };
        Floating.AreasChanged += areas => UpdateGlassAreas();

        // 面板上有东西在变（鼠标移过按钮、打字、滚动……）时，让地图整个重画一小段时间，
        // 毛玻璃才不会出现一块一块的。原因见 MapView.KeepFresh 的说明。
        // handledEventsToo 表示别的控件已经处理过的事件也要收到。
        AddHandler(PointerMovedEvent, OnAnyInput, RoutingStrategies.Tunnel, true);
        AddHandler(PointerPressedEvent, OnAnyInput, RoutingStrategies.Tunnel, true);
        AddHandler(PointerReleasedEvent, OnAnyInput, RoutingStrategies.Tunnel, true);
        AddHandler(PointerWheelChangedEvent, OnAnyInput, RoutingStrategies.Tunnel, true);
        AddHandler(KeyDownEvent, OnAnyInput, RoutingStrategies.Tunnel, true);
        AddHandler(TextInputEvent, OnAnyInput, RoutingStrategies.Tunnel, true);

        // 输入框里的光标会一闪一闪，每闪一下它那一小块也会单独重画，所以有输入框在用时也要定时整个重画。
        _caretTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _caretTimer.Tick += (sender, e) =>
        {
            if (FocusManager?.GetFocusedElement() is TextBox)
            {
                Map.KeepFresh(0.35);
            }
        };
        _caretTimer.Start();

        // 在地图上右键：弹出菜单。
        Map.MapMenuRequested += ShowMapMenu;

        // 编辑站点时在地图上选好了位置。
        Map.LocationPicked += (latitude, longitude) =>
        {
            if (DataContext is MainViewModel viewModel)
            {
                viewModel.StopEditor?.PickLocation(latitude, longitude);
            }
        };

        // 在地图上点了一个站点：正在编辑线路、打开了“在地图上点站追加”时，把它加进线路；否则跳到“站点”页看它。
        Map.StopClicked += stopId =>
        {
            if (DataContext is not MainViewModel viewModel)
            {
                return;
            }

            if (viewModel.IsLineTab && viewModel.LineEditor is { IsPickingStops: true } editor)
            {
                editor.AddStop(stopId);
            }
            else
            {
                viewModel.ShowStopCommand.Execute(stopId);
            }
        };
    }

    /// <summary>
    /// 数据管理里点“选择 JSON 文件导入”：弹出系统的选文件窗口，选好了就导入。
    /// </summary>
    /// <param name="sender">按钮。</param>
    /// <param name="e">事件参数，用不到。</param>
    private async void OnImportClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel viewModel)
        {
            return;
        }

        IReadOnlyList<IStorageFile> files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "选择要导入的 JSON 文件",
            AllowMultiple = false,
            FileTypeFilter = new[] { new FilePickerFileType("JSON 文件") { Patterns = new[] { "*.json" } } },
        });
        string? path = files.Count == 0 ? null : files[0].TryGetLocalPath();
        if (path != null)
        {
            await viewModel.Account.ImportAsync(path);
        }
    }

    /// <summary>
    /// 数据管理里点“导出到 JSON 文件”：弹出系统的保存窗口，选好位置就导出。
    /// </summary>
    /// <param name="sender">按钮。</param>
    /// <param name="e">事件参数，用不到。</param>
    private async void OnExportClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel viewModel)
        {
            return;
        }

        IStorageFile? file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "导出到 JSON 文件",
            SuggestedFileName = "busroute-export.json",
            DefaultExtension = "json",
            FileTypeChoices = new[] { new FilePickerFileType("JSON 文件") { Patterns = new[] { "*.json" } } },
        });
        string? path = file?.TryGetLocalPath();
        if (path != null)
        {
            viewModel.Account.Export(path);
        }
    }

    /// <summary>
    /// 把右上角按钮条和各个小窗口占的地方告诉地图。
    /// </summary>
    private void UpdateGlassAreas()
    {
        Map.GlassAreas = Floating.Areas.Prepend(Toolbar.Bounds).ToList();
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

    /// <summary>
    /// 窗口里有任何鼠标或键盘操作：不是在地图上的，就让地图整个重画一小段时间（等按钮变色之类的过渡动画走完）。
    /// </summary>
    /// <param name="sender">窗口。</param>
    /// <param name="e">事件参数。</param>
    private void OnAnyInput(object? sender, RoutedEventArgs e)
    {
        if (e.Source != Map)
        {
            Map.KeepFresh(0.4);
        }
    }

    /// <summary>
    /// 站点页里鼠标移到一条线路上：地图上突出这条线路。
    /// </summary>
    /// <param name="sender">那一行的按钮。</param>
    /// <param name="e">事件参数，用不到。</param>
    private void OnLineRowEnter(object? sender, PointerEventArgs e)
    {
        if (DataContext is MainViewModel viewModel && sender is Control { DataContext: LineLink link })
        {
            viewModel.HoveredLine = link.Line;
        }
    }

    /// <summary>
    /// 鼠标离开那一行：地图恢复原样。
    /// </summary>
    /// <param name="sender">那一行的按钮。</param>
    /// <param name="e">事件参数，用不到。</param>
    private void OnLineRowExit(object? sender, PointerEventArgs e)
    {
        if (DataContext is MainViewModel viewModel)
        {
            viewModel.HoveredLine = null;
        }
    }

    /// <summary>
    /// 在地图上点了右键：弹出菜单。点在站点上，菜单是对这个站的操作；
    /// 点在空白处，可以把这个位置当作起点或终点。
    /// </summary>
    /// <param name="stopId">点中的站点编号；没点中站点时是 -1。</param>
    /// <param name="latitude">点的位置的纬度。</param>
    /// <param name="longitude">点的位置的经度。</param>
    private void ShowMapMenu(int stopId, double latitude, double longitude)
    {
        if (DataContext is not MainViewModel viewModel)
        {
            return;
        }

        ContextMenu menu = new ContextMenu();
        if (stopId >= 0)
        {
            // 点在站点上：对这个站的操作。第一行是站名，不能点。
            int id = stopId;
            menu.Items.Add(new MenuItem { Header = viewModel.Service.GetStopName(stopId), IsEnabled = false });
            menu.Items.Add(new Separator());
            menu.Items.Add(MenuEntry("查看这个站", () => viewModel.ShowStopCommand.Execute(id)));
            menu.Items.Add(MenuEntry("从这个站出发", () => viewModel.SetFrom(id)));
            menu.Items.Add(MenuEntry("到这个站去", () => viewModel.SetTo(id)));
        }
        else
        {
            // 点在空白处：以这个位置为起点或终点（先走到附近的站），也可以看看最近的站。
            menu.Items.Add(MenuEntry("从这里出发", () => viewModel.SetFromLocation(latitude, longitude)));
            menu.Items.Add(MenuEntry("到这里去", () => viewModel.SetToLocation(latitude, longitude)));

            // 管理员：在这里新建一个站。
            if (viewModel.Account.IsAdmin)
            {
                menu.Items.Add(MenuEntry("在这里新建站点", () => viewModel.NewStopAt(latitude, longitude)));
            }

            Stop? nearest = viewModel.FindNearestStop(latitude, longitude, out double meters);
            if (nearest != null)
            {
                int id = nearest.Id;
                menu.Items.Add(new Separator());
                menu.Items.Add(MenuEntry(
                    "查看最近的站：" + nearest.Name + "（约 " + Math.Round(meters) + " 米）",
                    () => viewModel.ShowStopCommand.Execute(id)));
            }
        }

        menu.Items.Add(new Separator());
        menu.Items.Add(new MenuItem
        {
            Header = "纬度 " + latitude.ToString("F5") + "，经度 " + longitude.ToString("F5"),
            IsEnabled = false,
        });

        // 菜单出现在鼠标的位置。
        menu.Open(Map);
    }

    /// <summary>
    /// 生成一个菜单项。
    /// </summary>
    /// <param name="text">菜单项上的字。</param>
    /// <param name="action">点了以后做什么。</param>
    /// <returns>菜单项。</returns>
    private static MenuItem MenuEntry(string text, Action action)
    {
        MenuItem item = new MenuItem { Header = text };
        item.Click += (sender, e) => action();
        return item;
    }
}