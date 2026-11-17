using BusRoute.Core.Routing;

using CommunityToolkit.Mvvm.ComponentModel;

namespace BusRoute.Gui.ViewModels;

/// <summary>
/// 查询选项：会改变查询结果的设置（和只影响外观的 <see cref="DisplaySettings"/> 分开）。
/// 放在“路线”页输入卡的下面，自动保存到数据库旁边的 query.json。
/// </summary>
public partial class QuerySettings : ViewModelBase
{
    /// <summary>步行上限可以选的几个值（米）。0 表示只能在同一个站换乘，也不能从附近的站上车。</summary>
    public static readonly int[] WalkChoices = { 0, 200, 300, 500, 800, 1000 };

    /// <summary>每一段步行最多走多少米：换乘时，以及起点终点和车站之间。</summary>
    [ObservableProperty]
    public partial int MaxWalkMeters { get; set; } = RouteOptions.DefaultMaxWalkMeters;
}