namespace BusRoute.Core.Routing;

/// <summary>
/// 提供给用户挑选的一个乘车方案，带着说明它好在哪里的标签。
/// </summary>
public class PlanOption
{
    /// <summary>
    /// 创建一个待选方案。
    /// </summary>
    /// <param name="label">标签，例如“时间最短”；几种策略算出同一个方案时写成“时间最短 / 站数最少”。</param>
    /// <param name="itinerary">乘车方案。</param>
    /// <param name="strategy">算出这个方案的策略；几种策略算出同一个方案时是第一种。</param>
    public PlanOption(string label, Itinerary itinerary, Strategy strategy = Strategy.ShortestTime)
    {
        Label = label;
        Itinerary = itinerary;
        Strategy = strategy;
    }

    /// <summary>标签：这个方案是按哪种（或哪几种）策略算出来的。</summary>
    public string Label { get; }

    /// <summary>乘车方案。</summary>
    public Itinerary Itinerary { get; }

    /// <summary>算出这个方案的策略；几种策略算出同一个方案时是第一种。回放搜索过程时按它重新搜。</summary>
    public Strategy Strategy { get; }
}