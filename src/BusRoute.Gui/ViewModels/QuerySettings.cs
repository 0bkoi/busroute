using AvaloniaKit.Settings;

using BusRoute.Core.Routing;

using CommunityToolkit.Mvvm.ComponentModel;

namespace BusRoute.Gui.ViewModels;

/// <summary>
/// 规划设置：会改变查询结果的设置（和只影响外观的 <see cref="DisplaySettings"/> 分开）。
/// 右上角“规划设置”面板按属性上的 <see cref="SettingAttribute"/> 自动生成控件，自动保存到数据库旁边的 query.json。
/// <para>
/// 交通方式和步行上限是查询条件（<see cref="RouteOptions"/>），改了直接重新查；
/// 速度和等车时间决定边上的分钟数（<see cref="TravelSpeeds"/>），改了要先重新建图。
/// </para>
/// </summary>
public partial class QuerySettings : ViewModelBase
{
    /// <summary>能不能坐公交。</summary>
    [ObservableProperty]
    [Setting("交通方式", "坐公交")]
    public partial bool UseBus { get; set; } = true;

    /// <summary>能不能坐地铁。</summary>
    [ObservableProperty]
    [Setting("交通方式", "坐地铁", Tip = "包括 S 字头的市域快线")]
    public partial bool UseMetro { get; set; } = true;

    /// <summary>每一段步行最多走多少米：换乘时，以及起点终点和车站之间。</summary>
    [ObservableProperty]
    [Setting("步行", "每段不超过", Min = 0, Max = TransitGraph.MaxWalkEdgeMeters, Step = 100, Unit = "米",
        Tip = "换乘时、以及起点终点和车站之间，每一段最多走多远。0 表示只在同一个站换乘。")]
    public partial int MaxWalkMeters { get; set; } = RouteOptions.DefaultMaxWalkMeters;

    /// <summary>步行速度（米每分钟）。</summary>
    [ObservableProperty]
    [Setting("步行", "步行速度", Min = 40, Max = 120, Step = 5, Unit = "米/分", Tip = "80 米每分钟约等于每小时 4.8 公里")]
    public partial int WalkMetersPerMinute { get; set; } = 80;

    /// <summary>公交平均车速（公里每小时）。</summary>
    [ObservableProperty]
    [Setting("公交", "平均车速", Min = 8, Max = 40, Step = 1, Unit = "公里/时", Tip = "包括在站上停靠的时间")]
    public partial double BusKmh { get; set; } = TravelSpeeds.StandardBusKmh;

    /// <summary>每次上公交平均等多少分钟。</summary>
    [ObservableProperty]
    [Setting("公交", "平均等车", Min = 1, Max = 20, Unit = "分钟")]
    public partial int BusWaitMinutes { get; set; } = 5;

    /// <summary>地铁平均车速（公里每小时）。</summary>
    [ObservableProperty]
    [Setting("地铁", "平均车速", Min = 20, Max = 80, Step = 1, Unit = "公里/时", Tip = "包括在站上停靠的时间")]
    public partial double MetroKmh { get; set; } = 35;

    /// <summary>每次坐地铁平均等多少分钟，包括进站走到站台的时间。</summary>
    [ObservableProperty]
    [Setting("地铁", "进站和等车", Min = 1, Max = 20, Unit = "分钟")]
    public partial int MetroWaitMinutes { get; set; } = 4;

    /// <summary>
    /// 这次查询的条件（策略之后再按需要换）。
    /// </summary>
    /// <returns>查询条件。</returns>
    public RouteOptions ToRouteOptions()
    {
        return new RouteOptions { MaxWalkMeters = MaxWalkMeters, UseBus = UseBus, UseMetro = UseMetro };
    }

    /// <summary>
    /// 建图用的速度和等车时间。
    /// </summary>
    /// <returns>速度和等车时间。</returns>
    public TravelSpeeds ToSpeeds()
    {
        return new TravelSpeeds
        {
            BusKmh = BusKmh,
            BusWaitMinutes = BusWaitMinutes,
            MetroKmh = MetroKmh,
            MetroWaitMinutes = MetroWaitMinutes,
            WalkMetersPerMinute = WalkMetersPerMinute,
        };
    }
}