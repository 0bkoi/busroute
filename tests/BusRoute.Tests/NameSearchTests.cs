using BusRoute.Core;

namespace BusRoute.Tests;

/// <summary>
/// 模糊查找的规则：分档是否正确，排序是否符合预期。
/// </summary>
public class NameSearchTests
{
    [Theory]
    [InlineData("鼓楼", "鼓楼", NameSearch.RankPrefix)]
    [InlineData("鼓楼", "鼓楼医院", NameSearch.RankPrefix)]
    [InlineData("D1", "D1路(甲--乙)", NameSearch.RankPrefix)]
    [InlineData("d1", "D1路", NameSearch.RankPrefix)]
    [InlineData("D1", "D10路(甲--乙)", NameSearch.RankPrefixOfNumber)]
    [InlineData("鼓楼", "中央路·鼓楼", NameSearch.RankContains)]
    [InlineData("南邮", "南京邮电大学", NameSearch.RankScattered)]
    [InlineData("新口", "新街口南", NameSearch.RankScattered)]
    [InlineData("新口", "新庄广场东", NameSearch.NoMatch)]
    [InlineData("新口", "口腔医院新院区", NameSearch.NoMatch)]
    public void RankPutsNameInExpectedTier(string keyword, string name, int expected)
    {
        Assert.Equal(expected, NameSearch.Rank(keyword, name));
    }

    [Fact]
    public void SearchSortsByTierThenByLength()
    {
        string[] names = { "D10路(甲--乙)", "中山D1", "D1路(长长长长长--乙)", "D1路(甲--乙)", "2路", "D型1号" };
        int[] found = NameSearch.Search("D1", names);

        // 第一档两条 D1 路，短的在前；然后是 D10 路；然后是中间包含的；最后是隔字匹配的。“2路”不匹配。
        Assert.Equal(new int[] { 3, 2, 0, 1, 5 }, found);
    }

    [Fact]
    public void ExactMatchComesFirst()
    {
        string[] names = { "鼓楼医院", "中央路·鼓楼", "鼓楼" };
        Assert.Equal(new int[] { 2, 0, 1 }, NameSearch.Search("鼓楼", names));
    }

    [Fact]
    public void SameTierAndLengthKeepsOriginalOrder()
    {
        string[] names = { "D1路(乙--甲)", "D1路(甲--乙)" };
        Assert.Equal(new int[] { 0, 1 }, NameSearch.Search("D1", names));
    }

    [Fact]
    public void EmptyKeywordReturnsEverythingInOriginalOrder()
    {
        string[] names = { "很长的名字", "短", "中等的" };
        Assert.Equal(new int[] { 0, 1, 2 }, NameSearch.Search("", names));
    }

    [Fact]
    public void SubsequenceNeedsCorrectOrder()
    {
        Assert.True(NameSearch.IsSubsequence("d1", "D1上行"));
        Assert.False(NameSearch.IsSubsequence("站南", "南京站"));
        Assert.False(NameSearch.IsSubsequence("", "南京站"));
    }
}