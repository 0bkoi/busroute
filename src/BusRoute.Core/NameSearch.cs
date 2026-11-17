namespace BusRoute.Core;

/// <summary>
/// 按关键字模糊查找名字。站点和线路的查找都用它，规则只写这一份。
/// 匹配分四档，档越小越好；同一档里名字短的排前面（名字越短，关键字占的比例越大，越可能是想找的）：
/// <list type="number">
/// <item>名字以关键字开头，而且关键字后面不是数字。例如“D1”对“D1路”，“鼓楼”对“鼓楼”和“鼓楼医院”。</item>
/// <item>名字以关键字开头，但后面紧跟着数字，说明关键字只是一个更长编号的前半截。例如“D1”对“D10路”。</item>
/// <item>名字中间连续包含关键字。例如“鼓楼”对“中央路·鼓楼”。</item>
/// <item>关键字的每个字按顺序出现在名字里，中间可以隔着别的字。例如“南邮”对“南京邮电大学”。</item>
/// </list>
/// 不区分字母大小写。名字和关键字完全相同时属于第一档，又是这一档里最短的，所以总是排第一。
/// </summary>
public static class NameSearch
{
    /// <summary>不匹配。</summary>
    public const int NoMatch = -1;

    /// <summary>第一档：以关键字开头，关键字后面不是数字。</summary>
    public const int RankPrefix = 0;

    /// <summary>第二档：以关键字开头，但关键字后面紧跟着数字。</summary>
    public const int RankPrefixOfNumber = 1;

    /// <summary>第三档：中间连续包含关键字。</summary>
    public const int RankContains = 2;

    /// <summary>第四档：关键字的每个字按顺序出现，但不连续。</summary>
    public const int RankScattered = 3;

    /// <summary>
    /// 判断一个名字和关键字匹配到哪一档。
    /// </summary>
    /// <param name="keyword">关键字。</param>
    /// <param name="name">名字。</param>
    /// <returns>档次，0 到 3，越小越好；不匹配时返回 <see cref="NoMatch"/>。关键字为空时所有名字都算第一档。</returns>
    public static int Rank(string keyword, string name)
    {
        if (name.StartsWith(keyword, StringComparison.OrdinalIgnoreCase))
        {
            // 关键字后面的那个字符是数字，说明关键字只匹配了编号的前半截。
            bool numberContinues = name.Length > keyword.Length && char.IsDigit(name[keyword.Length]);
            return numberContinues ? RankPrefixOfNumber : RankPrefix;
        }

        if (name.Contains(keyword, StringComparison.OrdinalIgnoreCase))
        {
            return RankContains;
        }

        if (IsSubsequence(keyword, name))
        {
            return RankScattered;
        }

        return NoMatch;
    }

    /// <summary>
    /// 在一组名字里查找和关键字匹配的，按匹配程度从好到差排序。
    /// </summary>
    /// <param name="keyword">关键字；为空时返回全部名字，保持原来的顺序。</param>
    /// <param name="names">所有名字。</param>
    /// <returns>匹配的名字在 <paramref name="names"/> 里的下标，最好的排在最前面。</returns>
    public static int[] Search(string keyword, string[] names)
    {
        // 每个匹配的名字算一个“排序值”，值越小越靠前。
        List<long> keys = new List<long>();
        List<int> indexes = new List<int>();

        for (int i = 0; i < names.Length; i++)
        {
            int rank = Rank(keyword, names[i]);
            if (rank == NoMatch)
            {
                continue;
            }

            // 关键字为空时不比较长短，保持原来的顺序。
            int length = keyword.Length == 0 ? 0 : Math.Min(names[i].Length, 999);

            // 把三个比较依据拼成一个数：先比档次，档次相同比名字长度，长度也相同就按原来的先后。
            // 长度不超过 999，下标不超过一百万，所以三部分互不干扰。
            keys.Add((rank * 1000L + length) * 1000000L + i);
            indexes.Add(i);
        }

        // Array.Sort 按 keys 从小到大排序，并让 result 跟着一起调整位置。
        long[] sortKeys = keys.ToArray();
        int[] result = indexes.ToArray();
        Array.Sort(sortKeys, result);
        return result;
    }

    /// <summary>
    /// 判断关键字的每个字符是否都按顺序出现在文字里（不要求相邻）。
    /// </summary>
    /// <param name="keyword">关键字。</param>
    /// <param name="text">被查找的文字。</param>
    /// <returns>是则返回 true；关键字为空时返回 false。</returns>
    public static bool IsSubsequence(string keyword, string text)
    {
        if (keyword.Length == 0)
        {
            return false;
        }

        // matched 是关键字里已经对上的字符数。从左到右扫一遍文字，对上一个就前进一个。
        int matched = 0;
        for (int i = 0; i < text.Length && matched < keyword.Length; i++)
        {
            if (char.ToUpperInvariant(text[i]) == char.ToUpperInvariant(keyword[matched]))
            {
                matched++;
            }
        }

        return matched == keyword.Length;
    }
}