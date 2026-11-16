namespace BusRoute.Tests;

/// <summary>
/// 冒烟测试：只用来确认测试框架本身能跑，写出第一个真正的测试后删除。
/// </summary>
public class SmokeTests
{
    /// <summary>
    /// 测试框架可以运行并通过一个最简单的断言。
    /// </summary>
    [Fact]
    public void TestFrameworkRuns()
    {
        Assert.Equal(2, 1 + 1);
    }
}