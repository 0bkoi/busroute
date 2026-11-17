using BusRoute.Core.Model;
using BusRoute.Core.Routing;

namespace BusRoute.Gui.ViewModels;

/// <summary>
/// 界面上的一个起点或终点：交给 Core 查询用的 <see cref="Endpoint"/>，加上界面要显示的名字和位置。
/// </summary>
/// <param name="Endpoint">交给 Core 查询用的起点或终点。</param>
/// <param name="Name">显示的名字：站名，或者“地图上的点”。</param>
/// <param name="Text">写回输入框的文字：站名，或者“位置 纬度, 经度”。</param>
/// <param name="Location">位置（GCJ-02）。站点没有位置时经纬度都是 0。</param>
public sealed record Place(Endpoint Endpoint, string Name, string Text, GeoPoint Location);