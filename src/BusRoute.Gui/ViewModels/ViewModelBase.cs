using CommunityToolkit.Mvvm.ComponentModel;

namespace BusRoute.Gui.ViewModels;

/// <summary>
/// 所有视图模型的基类，提供“属性变化时通知界面刷新”的能力。
/// </summary>
public abstract class ViewModelBase : ObservableObject
{
}