using CommunityToolkit.Mvvm.ComponentModel;

namespace BusRoute.Gui.ViewModels;

/// <summary>
/// 主窗口的视图模型，保存主窗口要显示的数据。
/// </summary>
public partial class MainViewModel : ViewModelBase
{
    /// <summary>
    /// 主窗口上显示的欢迎文字。
    /// </summary>
    [ObservableProperty]
    public partial string Greeting { get; set; } = "Welcome to Avalonia!";
}