using System.Security.Cryptography;
using System.Text;

using BusRoute.Core.Model;

using Microsoft.Data.Sqlite;

namespace BusRoute.Core.Data;

/// <summary>
/// 数据库访问：把站点、线路和用户保存在一个 SQLite 文件里，
/// 并提供增（Add）、查（Get/Find）、改（Update）、删（Delete）操作。
/// 表结构参照公交数据的通用格式 GTFS 做了简化。
/// </summary>
public sealed class TransitDatabase : IDisposable
{
    /// <summary>到数据库文件的连接，对象存在期间一直打开。</summary>
    private readonly SqliteConnection _connection;

    /// <summary>批量操作用的事务；不在批量操作中时为 null。</summary>
    private SqliteTransaction? _batch;

    /// <summary>
    /// 打开数据库文件；文件不存在时自动创建，并建好所有的表。
    /// </summary>
    /// <param name="filePath">数据库文件的路径。</param>
    public TransitDatabase(string filePath)
    {
        SqliteConnectionStringBuilder builder = new SqliteConnectionStringBuilder();
        builder.DataSource = filePath;

        // 不使用连接池，这样关闭连接后文件立刻被释放。
        builder.Pooling = false;

        _connection = new SqliteConnection(builder.ConnectionString);
        _connection.Open();

        // 开启外键检查：删除线路时，它的站点序列会被一起删除。
        Execute("PRAGMA foreign_keys = ON");
        CreateTables();
    }

    /// <summary>
    /// 关闭数据库连接。
    /// </summary>
    public void Dispose()
    {
        _batch?.Dispose();
        _connection.Dispose();
    }

    /// <summary>
    /// 开始批量操作：之后的所有写入先攒着，等 <see cref="CommitBatch"/> 时一次写进文件。
    /// 导入几百条线路时，这样比每条线路单独写一次文件快很多。
    /// </summary>
    public void BeginBatch()
    {
        _batch = _connection.BeginTransaction();
    }

    /// <summary>
    /// 结束批量操作，把攒着的写入一次写进文件。
    /// </summary>
    public void CommitBatch()
    {
        if (_batch != null)
        {
            _batch.Commit();
            _batch.Dispose();
            _batch = null;
        }
    }

    /// <summary>
    /// 清空全部线路和站点（用户账号保留）。
    /// </summary>
    public void ClearTransitData()
    {
        // 先删引用别人的表，再删被引用的表。
        Execute("DELETE FROM line_stops");
        Execute("DELETE FROM line_shapes");
        Execute("DELETE FROM lines");
        Execute("DELETE FROM stops");
    }

    // ---------------------------------------------------------------- 站点

    /// <summary>
    /// 增：新增一个站点。
    /// </summary>
    /// <param name="name">站名，不能和已有站点重名。</param>
    /// <param name="latitude">纬度。</param>
    /// <param name="longitude">经度。</param>
    /// <returns>新站点的编号。</returns>
    /// <exception cref="InvalidOperationException">站名已存在时抛出。</exception>
    public int AddStop(string name, double latitude, double longitude)
    {
        if (FindStopByName(name) != null)
        {
            throw new InvalidOperationException("站点“" + name + "”已存在。");
        }

        using SqliteCommand command = CreateCommand(
            "INSERT INTO stops (name, lat, lon) VALUES ($name, $lat, $lon)");
        command.Parameters.AddWithValue("$name", name);
        command.Parameters.AddWithValue("$lat", latitude);
        command.Parameters.AddWithValue("$lon", longitude);
        command.ExecuteNonQuery();
        return GetLastInsertId();
    }

    /// <summary>
    /// 查：取出所有站点，按编号排序。
    /// </summary>
    /// <returns>站点列表。</returns>
    public List<Stop> GetStops()
    {
        List<Stop> stops = new List<Stop>();
        using SqliteCommand command = CreateCommand("SELECT id, name, lat, lon FROM stops ORDER BY id");
        using SqliteDataReader reader = command.ExecuteReader();

        // 每次 Read() 前进到下一行，没有更多行时返回 false。
        while (reader.Read())
        {
            stops.Add(new Stop(reader.GetInt32(0), reader.GetString(1), reader.GetDouble(2), reader.GetDouble(3)));
        }

        return stops;
    }

    /// <summary>
    /// 查：按站名找站点。
    /// </summary>
    /// <param name="name">站名。</param>
    /// <returns>找到的站点；不存在时返回 null。</returns>
    public Stop? FindStopByName(string name)
    {
        using SqliteCommand command = CreateCommand("SELECT id, name, lat, lon FROM stops WHERE name = $name");
        command.Parameters.AddWithValue("$name", name);
        using SqliteDataReader reader = command.ExecuteReader();
        if (reader.Read())
        {
            return new Stop(reader.GetInt32(0), reader.GetString(1), reader.GetDouble(2), reader.GetDouble(3));
        }

        return null;
    }

    /// <summary>
    /// 改：修改一个站点的站名和位置。
    /// </summary>
    /// <param name="stop">修改后的站点，按其中的编号找到要改的那一行。</param>
    /// <returns>找到并修改了返回 true；编号不存在返回 false。</returns>
    public bool UpdateStop(Stop stop)
    {
        using SqliteCommand command = CreateCommand(
            "UPDATE stops SET name = $name, lat = $lat, lon = $lon WHERE id = $id");
        command.Parameters.AddWithValue("$name", stop.Name);
        command.Parameters.AddWithValue("$lat", stop.Latitude);
        command.Parameters.AddWithValue("$lon", stop.Longitude);
        command.Parameters.AddWithValue("$id", stop.Id);
        return command.ExecuteNonQuery() > 0;
    }

    /// <summary>
    /// 删：删除一个站点。
    /// </summary>
    /// <param name="stopId">站点编号。</param>
    /// <returns>找到并删除了返回 true；编号不存在返回 false。</returns>
    /// <exception cref="InvalidOperationException">还有线路经过这个站时抛出。</exception>
    public bool DeleteStop(int stopId)
    {
        // 先检查有没有线路还在用这个站，有的话不允许删。
        using SqliteCommand check = CreateCommand("SELECT COUNT(*) FROM line_stops WHERE stop_id = $id");
        check.Parameters.AddWithValue("$id", stopId);
        long usedCount = (long)check.ExecuteScalar()!;
        if (usedCount > 0)
        {
            throw new InvalidOperationException("还有线路经过这个站点，不能删除。");
        }

        using SqliteCommand command = CreateCommand("DELETE FROM stops WHERE id = $id");
        command.Parameters.AddWithValue("$id", stopId);
        return command.ExecuteNonQuery() > 0;
    }

    // ---------------------------------------------------------------- 线路

    /// <summary>
    /// 增：新增一条线路。
    /// </summary>
    /// <param name="name">线路名，不能和已有线路重名。</param>
    /// <param name="firstBus">首班车时间。</param>
    /// <param name="lastBus">末班车时间。</param>
    /// <param name="stopIds">依次经过的站点编号。</param>
    /// <param name="minutesToNext">相邻两站之间的预估分钟数。</param>
    /// <param name="path">线路沿道路走过的形状，只用来画图；没有时可以不给。</param>
    /// <param name="stopPoints">这条线路在每一站实际停靠的站台位置，只用来画图；没有时可以不给。</param>
    /// <param name="mode">交通方式，默认是公交。</param>
    /// <param name="color">线路的官方颜色；没有时为空字符串。</param>
    /// <returns>新线路的编号。</returns>
    /// <exception cref="InvalidOperationException">线路名已存在时抛出。</exception>
    /// <exception cref="ArgumentException">线路数据不合法时抛出。</exception>
    public int AddLine(
        string name,
        string firstBus,
        string lastBus,
        int[] stopIds,
        int[] minutesToNext,
        GeoPoint[]? path = null,
        GeoPoint[]? stopPoints = null,
        TransitMode mode = TransitMode.Bus,
        string color = "")
    {
        if (FindLineByName(name) != null)
        {
            throw new InvalidOperationException("线路“" + name + "”已存在。");
        }

        // 借用 Line 的构造函数检查数据是否合法，不合法会在这里抛出异常。
        Line checkedLine = new Line(0, name, firstBus, lastBus, stopIds, minutesToNext, path, stopPoints, mode, color);

        // 事务：线路和它的站点序列要么都写进去，要么都不写。
        // 如果已经在批量操作里，就用批量操作的事务，不再另开。
        using SqliteTransaction? transaction = _batch == null ? _connection.BeginTransaction() : null;

        using SqliteCommand command = CreateCommand(
            "INSERT INTO lines (name, first_bus, last_bus, mode, color) VALUES ($name, $first, $last, $mode, $color)");
        command.Parameters.AddWithValue("$name", name);
        command.Parameters.AddWithValue("$first", firstBus);
        command.Parameters.AddWithValue("$last", lastBus);
        command.Parameters.AddWithValue("$mode", (int)mode);
        command.Parameters.AddWithValue("$color", color);
        command.ExecuteNonQuery();
        int lineId = GetLastInsertId();

        InsertLineStops(lineId, checkedLine);
        InsertLineShape(lineId, checkedLine.Path);
        transaction?.Commit();
        return lineId;
    }

    /// <summary>
    /// 查：取出所有线路（包括每条线路的站点序列和形状），按编号排序。
    /// </summary>
    /// <returns>线路列表。</returns>
    public List<Line> GetLines()
    {
        // 先读出每条线路的基本信息（不含站点序列）。
        List<LineRow> basics = new List<LineRow>();
        using (SqliteCommand command = CreateCommand(LineColumns + " ORDER BY id"))
        using (SqliteDataReader reader = command.ExecuteReader())
        {
            while (reader.Read())
            {
                basics.Add(ReadLineBasics(reader));
            }
        }

        // 再逐条读出站点序列和形状，组装成完整的 Line 对象。
        List<Line> lines = new List<Line>();
        for (int i = 0; i < basics.Count; i++)
        {
            lines.Add(ReadLine(basics[i]));
        }

        return lines;
    }

    /// <summary>
    /// 查：按线路名找线路。车次查询功能用它。
    /// </summary>
    /// <param name="name">线路名。</param>
    /// <returns>找到的线路；不存在时返回 null。</returns>
    public Line? FindLineByName(string name)
    {
        LineRow basics;
        using (SqliteCommand command = CreateCommand(LineColumns + " WHERE name = $name"))
        {
            command.Parameters.AddWithValue("$name", name);
            using SqliteDataReader reader = command.ExecuteReader();
            if (!reader.Read())
            {
                return null;
            }

            basics = ReadLineBasics(reader);
        }

        return ReadLine(basics);
    }

    /// <summary>
    /// 改：修改一条线路的名字、首末班时间、站点序列、站间时间和形状。
    /// </summary>
    /// <param name="line">修改后的线路，按其中的编号找到要改的那一条。</param>
    /// <returns>找到并修改了返回 true；编号不存在返回 false。</returns>
    public bool UpdateLine(Line line)
    {
        using SqliteTransaction? transaction = _batch == null ? _connection.BeginTransaction() : null;

        using SqliteCommand command = CreateCommand(
            "UPDATE lines SET name = $name, first_bus = $first, last_bus = $last, mode = $mode, color = $color WHERE id = $id");
        command.Parameters.AddWithValue("$name", line.Name);
        command.Parameters.AddWithValue("$first", line.FirstBus);
        command.Parameters.AddWithValue("$last", line.LastBus);
        command.Parameters.AddWithValue("$mode", (int)line.Mode);
        command.Parameters.AddWithValue("$color", line.Color);
        command.Parameters.AddWithValue("$id", line.Id);
        if (command.ExecuteNonQuery() == 0)
        {
            return false;
        }

        // 站点序列的修改方式：把旧的全部删掉，再按新的重新写入。
        using SqliteCommand deleteStops = CreateCommand("DELETE FROM line_stops WHERE line_id = $id");
        deleteStops.Parameters.AddWithValue("$id", line.Id);
        deleteStops.ExecuteNonQuery();

        InsertLineStops(line.Id, line);

        // 形状也是同样的改法：旧的全部删掉，按新的重新写入。
        using SqliteCommand deleteShape = CreateCommand("DELETE FROM line_shapes WHERE line_id = $id");
        deleteShape.Parameters.AddWithValue("$id", line.Id);
        deleteShape.ExecuteNonQuery();
        InsertLineShape(line.Id, line.Path);

        transaction?.Commit();
        return true;
    }

    /// <summary>
    /// 删：删除一条线路，它的站点序列和形状会被一起删除。
    /// </summary>
    /// <param name="lineId">线路编号。</param>
    /// <returns>找到并删除了返回 true；编号不存在返回 false。</returns>
    public bool DeleteLine(int lineId)
    {
        using SqliteCommand command = CreateCommand("DELETE FROM lines WHERE id = $id");
        command.Parameters.AddWithValue("$id", lineId);
        return command.ExecuteNonQuery() > 0;
    }

    // ---------------------------------------------------------------- 用户

    /// <summary>
    /// 增：新增一个用户。密码不直接保存，只保存加盐后的哈希值。
    /// </summary>
    /// <param name="name">用户名，不能和已有用户重名。</param>
    /// <param name="password">密码。</param>
    /// <param name="role">用户身份。</param>
    /// <exception cref="InvalidOperationException">用户名已存在时抛出。</exception>
    public void AddUser(string name, string password, UserRole role)
    {
        if (UserExists(name))
        {
            throw new InvalidOperationException("用户“" + name + "”已存在。");
        }

        // 盐是一段随机字符，让相同的密码得到不同的哈希值。
        string salt = Convert.ToHexString(RandomNumberGenerator.GetBytes(8));

        using SqliteCommand command = CreateCommand(
            "INSERT INTO users (name, salt, password_hash, role) VALUES ($name, $salt, $hash, $role)");
        command.Parameters.AddWithValue("$name", name);
        command.Parameters.AddWithValue("$salt", salt);
        command.Parameters.AddWithValue("$hash", HashPassword(salt, password));
        command.Parameters.AddWithValue("$role", (int)role);
        command.ExecuteNonQuery();
    }

    /// <summary>
    /// 查：取出所有用户，按用户名排序。
    /// </summary>
    /// <returns>用户列表（不含密码）。</returns>
    public List<UserAccount> GetUsers()
    {
        List<UserAccount> users = new List<UserAccount>();
        using SqliteCommand command = CreateCommand("SELECT name, role FROM users ORDER BY name");
        using SqliteDataReader reader = command.ExecuteReader();
        while (reader.Read())
        {
            users.Add(new UserAccount(reader.GetString(0), (UserRole)reader.GetInt32(1)));
        }

        return users;
    }

    /// <summary>
    /// 查：检查用户名和密码，用于登录。
    /// </summary>
    /// <param name="name">用户名。</param>
    /// <param name="password">密码。</param>
    /// <returns>登录成功返回用户账号；用户名不存在或密码错误返回 null。</returns>
    public UserAccount? CheckLogin(string name, string password)
    {
        using SqliteCommand command = CreateCommand(
            "SELECT salt, password_hash, role FROM users WHERE name = $name");
        command.Parameters.AddWithValue("$name", name);
        using SqliteDataReader reader = command.ExecuteReader();
        if (!reader.Read())
        {
            return null;
        }

        string salt = reader.GetString(0);
        string storedHash = reader.GetString(1);

        // 用同样的盐把输入的密码再算一次哈希，和保存的比较。
        if (HashPassword(salt, password) != storedHash)
        {
            return null;
        }

        return new UserAccount(name, (UserRole)reader.GetInt32(2));
    }

    /// <summary>
    /// 改：修改一个用户的身份。
    /// </summary>
    /// <param name="name">用户名。</param>
    /// <param name="role">新的身份。</param>
    /// <returns>找到并修改了返回 true；用户不存在返回 false。</returns>
    public bool UpdateUserRole(string name, UserRole role)
    {
        using SqliteCommand command = CreateCommand("UPDATE users SET role = $role WHERE name = $name");
        command.Parameters.AddWithValue("$role", (int)role);
        command.Parameters.AddWithValue("$name", name);
        return command.ExecuteNonQuery() > 0;
    }

    /// <summary>
    /// 删：删除一个用户。
    /// </summary>
    /// <param name="name">用户名。</param>
    /// <returns>找到并删除了返回 true；用户不存在返回 false。</returns>
    public bool DeleteUser(string name)
    {
        using SqliteCommand command = CreateCommand("DELETE FROM users WHERE name = $name");
        command.Parameters.AddWithValue("$name", name);
        return command.ExecuteNonQuery() > 0;
    }

    // ---------------------------------------------------------------- 内部辅助函数

    /// <summary>
    /// 计算密码的哈希值：把盐和密码拼在一起做 SHA-256。
    /// </summary>
    /// <param name="salt">盐。</param>
    /// <param name="password">密码。</param>
    /// <returns>十六进制字符串形式的哈希值。</returns>
    private static string HashPassword(string salt, string password)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(salt + password);
        return Convert.ToHexString(SHA256.HashData(bytes));
    }

    /// <summary>
    /// 建表。表已经存在时什么也不做，所以每次打开数据库都可以调用。
    /// </summary>
    private void CreateTables()
    {
        // 站点表：站名唯一，同名站点就是同一个站。
        Execute(
            "CREATE TABLE IF NOT EXISTS stops (" +
            "id INTEGER PRIMARY KEY, " +
            "name TEXT NOT NULL UNIQUE, " +
            "lat REAL NOT NULL, " +
            "lon REAL NOT NULL)");

        // 线路表：一行是一条单方向的线路。
        Execute(
            "CREATE TABLE IF NOT EXISTS lines (" +
            "id INTEGER PRIMARY KEY, " +
            "name TEXT NOT NULL UNIQUE, " +
            "first_bus TEXT NOT NULL, " +
            "last_bus TEXT NOT NULL)");

        // 线路站点表：线路 line_id 的第 seq 站是 stop_id，
        // 到下一站要 minutes_to_next 分钟（终点站这一列为空），
        // 这条线路在这一站停靠的站台位置是 (lat, lon)（不知道时为空）。
        Execute(
            "CREATE TABLE IF NOT EXISTS line_stops (" +
            "line_id INTEGER NOT NULL REFERENCES lines(id) ON DELETE CASCADE, " +
            "seq INTEGER NOT NULL, " +
            "stop_id INTEGER NOT NULL REFERENCES stops(id), " +
            "minutes_to_next INTEGER, " +
            "lat REAL, " +
            "lon REAL, " +
            "PRIMARY KEY (line_id, seq))");

        // 旧版本建的库里 line_stops 没有站台位置这两列，补上。旧数据这两列为空，画图时改用站点的位置。
        AddColumnIfMissing("line_stops", "lat", "REAL");
        AddColumnIfMissing("line_stops", "lon", "REAL");

        // 交通方式（0 公交，1 地铁）和线路的官方颜色。旧版本建的库没有这两列，补上；旧数据都是公交、没有颜色。
        AddColumnIfMissing("lines", "mode", "INTEGER NOT NULL DEFAULT 0");
        AddColumnIfMissing("lines", "color", "TEXT NOT NULL DEFAULT ''");

        // 线路形状表：线路 line_id 沿道路走过的第 seq 个点的经纬度。只用来画图。
        // 结构和 line_stops 一样，一个点一行；删除线路时它的形状也一起删除。
        Execute(
            "CREATE TABLE IF NOT EXISTS line_shapes (" +
            "line_id INTEGER NOT NULL REFERENCES lines(id) ON DELETE CASCADE, " +
            "seq INTEGER NOT NULL, " +
            "lat REAL NOT NULL, " +
            "lon REAL NOT NULL, " +
            "PRIMARY KEY (line_id, seq))");

        // 用户表：role 为 0 是普通用户，1 是管理员。
        Execute(
            "CREATE TABLE IF NOT EXISTS users (" +
            "name TEXT PRIMARY KEY, " +
            "salt TEXT NOT NULL, " +
            "password_hash TEXT NOT NULL, " +
            "role INTEGER NOT NULL)");
    }

    /// <summary>
    /// 给表补上一列；已经有这一列时什么也不做。用来升级旧版本建的数据库。
    /// </summary>
    /// <param name="table">表名。</param>
    /// <param name="column">列名。</param>
    /// <param name="type">列的类型。</param>
    private void AddColumnIfMissing(string table, string column, string type)
    {
        // PRAGMA table_info 列出表的每一列，第 2 个字段（下标 1）是列名。
        using (SqliteCommand command = CreateCommand("PRAGMA table_info(" + table + ")"))
        using (SqliteDataReader reader = command.ExecuteReader())
        {
            while (reader.Read())
            {
                if (reader.GetString(1) == column)
                {
                    return;
                }
            }
        }

        // 表名、列名、类型都是程序里写死的，不是用户输入，可以直接拼进语句。
        Execute("ALTER TABLE " + table + " ADD COLUMN " + column + " " + type);
    }

    /// <summary>
    /// 把一条线路的站点序列（以及站间时间、站台位置）写入 line_stops 表。
    /// </summary>
    /// <param name="lineId">线路编号。</param>
    /// <param name="line">线路，用它的站点、站间时间和站台位置。</param>
    private void InsertLineStops(int lineId, Line line)
    {
        bool hasPoints = line.StopPoints.Length == line.StopIds.Length;
        for (int seq = 0; seq < line.StopIds.Length; seq++)
        {
            using SqliteCommand command = CreateCommand(
                "INSERT INTO line_stops (line_id, seq, stop_id, minutes_to_next, lat, lon) " +
                "VALUES ($line, $seq, $stop, $minutes, $lat, $lon)");
            command.Parameters.AddWithValue("$line", lineId);
            command.Parameters.AddWithValue("$seq", seq);
            command.Parameters.AddWithValue("$stop", line.StopIds[seq]);

            // 终点站没有“到下一站的时间”，存成空值。
            if (seq < line.MinutesToNext.Length)
            {
                command.Parameters.AddWithValue("$minutes", line.MinutesToNext[seq]);
            }
            else
            {
                command.Parameters.AddWithValue("$minutes", DBNull.Value);
            }

            // 没有站台位置时也存成空值。
            if (hasPoints)
            {
                command.Parameters.AddWithValue("$lat", line.StopPoints[seq].Latitude);
                command.Parameters.AddWithValue("$lon", line.StopPoints[seq].Longitude);
            }
            else
            {
                command.Parameters.AddWithValue("$lat", DBNull.Value);
                command.Parameters.AddWithValue("$lon", DBNull.Value);
            }

            command.ExecuteNonQuery();
        }
    }

    /// <summary>
    /// 把一条线路的形状写入 line_shapes 表。没有形状（数组为空）时什么也不写。
    /// </summary>
    /// <param name="lineId">线路编号。</param>
    /// <param name="path">线路沿道路走过的一串点。</param>
    private void InsertLineShape(int lineId, GeoPoint[] path)
    {
        for (int seq = 0; seq < path.Length; seq++)
        {
            using SqliteCommand command = CreateCommand(
                "INSERT INTO line_shapes (line_id, seq, lat, lon) VALUES ($line, $seq, $lat, $lon)");
            command.Parameters.AddWithValue("$line", lineId);
            command.Parameters.AddWithValue("$seq", seq);
            command.Parameters.AddWithValue("$lat", path[seq].Latitude);
            command.Parameters.AddWithValue("$lon", path[seq].Longitude);
            command.ExecuteNonQuery();
        }
    }

    /// <summary>
    /// 读出一条线路的形状。
    /// </summary>
    /// <param name="lineId">线路编号。</param>
    /// <returns>线路沿道路走过的一串点；没有形状时是空数组。</returns>
    private GeoPoint[] ReadLineShape(int lineId)
    {
        List<GeoPoint> path = new List<GeoPoint>();
        using SqliteCommand command = CreateCommand(
            "SELECT lat, lon FROM line_shapes WHERE line_id = $id ORDER BY seq");
        command.Parameters.AddWithValue("$id", lineId);
        using SqliteDataReader reader = command.ExecuteReader();
        while (reader.Read())
        {
            path.Add(new GeoPoint(reader.GetDouble(0), reader.GetDouble(1)));
        }

        return path.ToArray();
    }

    /// <summary>读线路基本信息的查询语句，后面再接 WHERE 或 ORDER BY。列的顺序和 <see cref="ReadLineBasics"/> 对应。</summary>
    private const string LineColumns = "SELECT id, name, first_bus, last_bus, mode, color FROM lines";

    /// <summary>
    /// 从查询结果的当前行读出线路的基本信息（lines 表的一行）。
    /// </summary>
    /// <param name="reader">按 <see cref="LineColumns"/> 查出的结果。</param>
    /// <returns>线路的基本信息。</returns>
    private static LineRow ReadLineBasics(SqliteDataReader reader)
    {
        return new LineRow(
            reader.GetInt32(0),
            reader.GetString(1),
            reader.GetString(2),
            reader.GetString(3),
            (TransitMode)reader.GetInt32(4),
            reader.GetString(5));
    }

    /// <summary>
    /// 读出一条线路的站点序列和形状，和基本信息一起组装成完整的 Line 对象。
    /// </summary>
    /// <param name="basics">线路的基本信息（编号、名字、首末班、交通方式、颜色）。</param>
    /// <returns>完整的线路对象。</returns>
    private Line ReadLine(LineRow basics)
    {
        int id = basics.Id;
        List<int> stopIds = new List<int>();
        List<int> minutes = new List<int>();
        List<GeoPoint> points = new List<GeoPoint>();
        bool allPoints = true;

        using SqliteCommand command = CreateCommand(
            "SELECT stop_id, minutes_to_next, lat, lon FROM line_stops WHERE line_id = $id ORDER BY seq");
        command.Parameters.AddWithValue("$id", id);
        using SqliteDataReader reader = command.ExecuteReader();
        while (reader.Read())
        {
            stopIds.Add(reader.GetInt32(0));

            // 终点站的 minutes_to_next 是空值，跳过。
            if (!reader.IsDBNull(1))
            {
                minutes.Add(reader.GetInt32(1));
            }

            // 站台位置：有一站缺了就当整条线路都没有。
            if (reader.IsDBNull(2) || reader.IsDBNull(3))
            {
                allPoints = false;
            }
            else
            {
                points.Add(new GeoPoint(reader.GetDouble(2), reader.GetDouble(3)));
            }
        }

        GeoPoint[]? stopPoints = allPoints ? points.ToArray() : null;
        return new Line(
            id,
            basics.Name,
            basics.FirstBus,
            basics.LastBus,
            stopIds.ToArray(),
            minutes.ToArray(),
            ReadLineShape(id),
            stopPoints,
            basics.Mode,
            basics.Color);
    }

    /// <summary>
    /// 判断某个用户名是否已存在。
    /// </summary>
    /// <param name="name">用户名。</param>
    /// <returns>存在返回 true。</returns>
    private bool UserExists(string name)
    {
        using SqliteCommand command = CreateCommand("SELECT COUNT(*) FROM users WHERE name = $name");
        command.Parameters.AddWithValue("$name", name);
        return (long)command.ExecuteScalar()! > 0;
    }

    /// <summary>
    /// 取刚刚插入的那一行的编号。
    /// </summary>
    /// <returns>SQLite 自动分配的编号。</returns>
    private int GetLastInsertId()
    {
        using SqliteCommand command = CreateCommand("SELECT last_insert_rowid()");
        return (int)(long)command.ExecuteScalar()!;
    }

    /// <summary>
    /// 创建一条 SQL 命令。SQL 里以 $ 开头的是参数，之后用 Parameters 填值，
    /// 这样用户输入的内容不会被当成 SQL 语句执行。
    /// </summary>
    /// <param name="sql">SQL 语句。</param>
    /// <returns>还没执行的命令对象。</returns>
    private SqliteCommand CreateCommand(string sql)
    {
        SqliteCommand command = _connection.CreateCommand();
        command.CommandText = sql;
        return command;
    }

    /// <summary>
    /// 执行一条不带参数、不需要结果的 SQL 语句。
    /// </summary>
    /// <param name="sql">SQL 语句。</param>
    private void Execute(string sql)
    {
        using SqliteCommand command = CreateCommand(sql);
        command.ExecuteNonQuery();
    }

    /// <summary>
    /// lines 表的一行：线路的基本信息，不含站点序列和形状。
    /// </summary>
    /// <param name="Id">线路编号。</param>
    /// <param name="Name">线路名。</param>
    /// <param name="FirstBus">首班车时间。</param>
    /// <param name="LastBus">末班车时间。</param>
    /// <param name="Mode">交通方式。</param>
    /// <param name="Color">官方颜色。</param>
    private sealed record LineRow(int Id, string Name, string FirstBus, string LastBus, TransitMode Mode, string Color);
}