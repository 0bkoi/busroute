using BusRoute.Core.Model;

namespace BusRoute.Core.Data;

/// <summary>
/// 预先设置的示例数据：第一次运行时写入数据库，之后不再重复写入。
/// 站名取自南京，线路走向和站间时间是为演示编写的近似值。
/// </summary>
public static class SampleData
{
    /// <summary>默认管理员的用户名。</summary>
    public const string AdminName = "admin";

    /// <summary>默认管理员的密码。</summary>
    public const string AdminPassword = "admin123";

    /// <summary>默认普通用户的用户名。</summary>
    public const string UserName = "user";

    /// <summary>默认普通用户的密码。</summary>
    public const string UserPassword = "user123";

    /// <summary>
    /// 数据库是刚创建的（还没有任何用户）就写入默认账号和示例线路，否则什么也不做。
    /// </summary>
    /// <param name="database">已打开的数据库。</param>
    public static void SeedIfEmpty(TransitDatabase database)
    {
        // 一个用户都没有，说明数据库是刚创建的。只在这时写入示例数据：
        // 管理员之后清空线路或导入真实数据，下次启动不会又把示例线路加回来。
        if (database.GetUsers().Count > 0)
        {
            return;
        }

        database.AddUser(AdminName, AdminPassword, UserRole.Admin);
        database.AddUser(UserName, UserPassword, UserRole.User);

        if (database.GetLines().Count == 0 && database.GetStops().Count == 0)
        {
            AddStops(database);
            AddLines(database);
        }
    }

    /// <summary>
    /// 写入示例站点。
    /// </summary>
    /// <param name="database">数据库。</param>
    private static void AddStops(TransitDatabase database)
    {
        database.AddStop("南邮仙林校区", 32.113, 118.931);
        database.AddStop("仙林中心", 32.097, 118.917);
        database.AddStop("学则路", 32.090, 118.903);
        database.AddStop("马群", 32.052, 118.892);
        database.AddStop("钟灵街", 32.047, 118.864);
        database.AddStop("孝陵卫", 32.040, 118.848);
        database.AddStop("下马坊", 32.037, 118.836);
        database.AddStop("苜蓿园", 32.036, 118.825);
        database.AddStop("明故宫", 32.039, 118.814);
        database.AddStop("西安门", 32.040, 118.800);
        database.AddStop("大行宫", 32.041, 118.792);
        database.AddStop("新街口", 32.042, 118.784);
        database.AddStop("南京站", 32.087, 118.797);
        database.AddStop("玄武门", 32.071, 118.784);
        database.AddStop("鼓楼", 32.060, 118.783);
        database.AddStop("珠江路", 32.050, 118.784);
        database.AddStop("张府园", 32.033, 118.783);
        database.AddStop("三山街", 32.025, 118.782);
        database.AddStop("中华门", 32.012, 118.779);
        database.AddStop("南京南站", 31.969, 118.798);
        database.AddStop("新庄", 32.079, 118.814);
        database.AddStop("鸡鸣寺", 32.057, 118.795);
        database.AddStop("浮桥", 32.049, 118.793);
        database.AddStop("常府街", 32.035, 118.792);
        database.AddStop("夫子庙", 32.022, 118.789);
    }

    /// <summary>
    /// 写入示例线路，每条线路写上行和下行两个方向。
    /// </summary>
    /// <param name="database">数据库。</param>
    private static void AddLines(TransitDatabase database)
    {
        AddBothDirections(
            database,
            "D1",
            "06:00",
            "22:30",
            new string[] { "南邮仙林校区", "仙林中心", "学则路", "马群", "钟灵街", "孝陵卫", "下马坊", "苜蓿园", "明故宫", "西安门", "大行宫", "新街口" },
            new int[] { 4, 3, 6, 4, 3, 2, 2, 3, 3, 2, 2 });

        AddBothDirections(
            database,
            "D2",
            "05:40",
            "23:00",
            new string[] { "南京站", "玄武门", "鼓楼", "珠江路", "新街口", "张府园", "三山街", "中华门", "南京南站" },
            new int[] { 3, 3, 2, 2, 2, 2, 3, 7 });

        AddBothDirections(
            database,
            "D3",
            "06:10",
            "22:00",
            new string[] { "南京站", "新庄", "鸡鸣寺", "浮桥", "大行宫", "常府街", "夫子庙", "南京南站" },
            new int[] { 4, 5, 2, 2, 2, 3, 9 });

        AddBothDirections(
            database,
            "D4",
            "06:30",
            "21:00",
            new string[] { "仙林中心", "新庄", "玄武门", "鼓楼" },
            new int[] { 15, 6, 3 });
    }

    /// <summary>
    /// 把一条线路按上行和下行各写一次：下行就是把站点和站间时间都倒过来。
    /// </summary>
    /// <param name="database">数据库。</param>
    /// <param name="name">线路名，写入时会加上“上行”“下行”。</param>
    /// <param name="firstBus">首班车时间。</param>
    /// <param name="lastBus">末班车时间。</param>
    /// <param name="stopNames">上行方向依次经过的站名。</param>
    /// <param name="minutes">上行方向相邻两站之间的分钟数。</param>
    private static void AddBothDirections(
        TransitDatabase database,
        string name,
        string firstBus,
        string lastBus,
        string[] stopNames,
        int[] minutes)
    {
        // 把站名换成站点编号。
        int[] stopIds = new int[stopNames.Length];
        for (int i = 0; i < stopNames.Length; i++)
        {
            stopIds[i] = database.FindStopByName(stopNames[i])!.Id;
        }

        database.AddLine(name + "上行", firstBus, lastBus, stopIds, minutes);

        // 下行：两个数组各自倒序。
        int[] reversedStops = new int[stopIds.Length];
        for (int i = 0; i < stopIds.Length; i++)
        {
            reversedStops[i] = stopIds[stopIds.Length - 1 - i];
        }

        int[] reversedMinutes = new int[minutes.Length];
        for (int i = 0; i < minutes.Length; i++)
        {
            reversedMinutes[i] = minutes[minutes.Length - 1 - i];
        }

        database.AddLine(name + "下行", firstBus, lastBus, reversedStops, reversedMinutes);
    }
}