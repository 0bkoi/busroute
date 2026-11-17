using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

using SkiaSharp;

namespace BusRoute.Gui.Views;

/// <summary>
/// 底图。网上的地图都切成一张张 256×256 像素的小图片，叫“瓦片”，按“缩放级别 / 列 / 行”编号：
/// 第 0 级整个世界是 1 张，每放大一级，每张分成 2×2 四张，所以第 z 级横竖各有 2 的 z 次方张。
/// 这个类负责三件事：算出当前画面需要哪些瓦片、把它们取来（先找硬盘，没有再下载并存到硬盘）、画出来。
/// 存过的瓦片下次直接从硬盘读，所以看过的地方没有网络也能显示。
/// </summary>
public sealed class TileLayer
{
    /// <summary>瓦片的边长，单位像素。</summary>
    public const int TileSize = 256;

    /// <summary>底图有瓦片的最大缩放级别。</summary>
    private const int MaxLevel = 18;

    /// <summary>内存里最多留多少张瓦片，超过就把最久没用到的清掉。</summary>
    private const int MaxTilesInMemory = 500;

    /// <summary>一张瓦片取失败以后，过多少秒才允许再试一次。</summary>
    private const int RetrySeconds = 15;

    /// <summary>
    /// 默认的瓦片下载地址：OpenStreetMap 的标准底图，三个数依次是缩放级别、列、行。
    /// 它是浅色的，取回来以后由 <see cref="Darken"/> 调成深色，和界面搭配。
    /// </summary>
    private const string OsmUrlTemplate = "https://tile.openstreetmap.org/{0}/{1}/{2}.png";

    /// <summary>
    /// 有 CARTO 的密钥时用的下载地址：CARTO 的深色底图（数据同样来自 OpenStreetMap），本身就是深色，不用再调。
    /// 前三个数依次是缩放级别、列、行，第四个是密钥。
    /// </summary>
    private const string CartoUrlTemplate = "https://basemaps.cartocdn.com/rastertiles/dark_all/{0}/{1}/{2}.png?key={3}";

    /// <summary>放 CARTO 密钥的文件名，和程序放在同一个目录；也可以用环境变量 BUSROUTE_CARTO_KEY 给。</summary>
    private const string CartoKeyFileName = "carto.key";

    /// <summary>CARTO 的密钥；没有时为 null，用 OpenStreetMap 的底图。程序启动时读一次。</summary>
    private static readonly string? CartoKey = ReadCartoKey();

    /// <summary>下载用的 HTTP 客户端，整个程序共用一个。</summary>
    private static readonly HttpClient Http = CreateHttpClient();

    /// <summary>
    /// 同时最多下载几张。OpenStreetMap 的瓦片服务是公益性质的，要求每个程序最多同时开两个连接；
    /// CARTO 没有这个限制，可以多开几个。
    /// </summary>
    private static readonly SemaphoreSlim DownloadSlots = new SemaphoreSlim(CartoKey == null ? 2 : 6);

    /// <summary>把浅色瓦片调成深色用的颜色变换，算一次，所有瓦片共用。</summary>
    private static readonly SKColorFilter DarkFilter = CreateDarkFilter();

    /// <summary>硬盘上存瓦片的目录。</summary>
    private readonly string _cacheDirectory;

    /// <summary>有新瓦片到了以后要做的事：让地图重画。</summary>
    private readonly Action _onTileReady;

    /// <summary>内存里已经取到的瓦片。</summary>
    private readonly Dictionary<(int Level, int X, int Y), Bitmap> _loaded =
        new Dictionary<(int Level, int X, int Y), Bitmap>();

    /// <summary>每张瓦片最近一次被画出来是在第几次重画，用来找出“最久没用到的”。</summary>
    private readonly Dictionary<(int Level, int X, int Y), long> _lastUsed =
        new Dictionary<(int Level, int X, int Y), long>();

    /// <summary>正在后台取的瓦片，避免同一张重复去取。</summary>
    private readonly HashSet<(int Level, int X, int Y)> _loading = new HashSet<(int Level, int X, int Y)>();

    /// <summary>取失败的瓦片和失败的时间，过一会儿才重试。</summary>
    private readonly Dictionary<(int Level, int X, int Y), DateTime> _failedAt =
        new Dictionary<(int Level, int X, int Y), DateTime>();

    /// <summary>每张还没取到的瓦片最近一次被画面需要是在第几次重画。排队下载时用它判断这张还要不要。</summary>
    private readonly Dictionary<(int Level, int X, int Y), long> _wantedAt =
        new Dictionary<(int Level, int X, int Y), long>();

    /// <summary>到现在一共重画了多少次。</summary>
    private long _frame;

    /// <summary>
    /// 创建底图。
    /// </summary>
    /// <param name="onTileReady">有新瓦片到了以后调用，一般是让地图重画。</param>
    public TileLayer(Action onTileReady)
    {
        _onTileReady = onTileReady;

        // 瓦片默认存在程序旁边的 tiles 目录，拷贝程序时可以一起带走；
        // 设置了环境变量 BUSROUTE_TILES 时改用它指定的目录。
        // 两种底图的瓦片分开放在各自的子目录里，换底图时不会混在一起。
        string root = Environment.GetEnvironmentVariable("BUSROUTE_TILES")
            ?? Path.Combine(AppContext.BaseDirectory, "tiles");
        _cacheDirectory = Path.Combine(root, CartoKey == null ? "osm" : "carto");
    }

    /// <summary>界面上要标注的底图来源。使用这些底图的条件就是标注来源。</summary>
    public static string Attribution
    {
        get
        {
            return CartoKey == null
                ? "底图 © OpenStreetMap contributors"
                : "底图 © OpenStreetMap contributors © CARTO";
        }
    }

    /// <summary>
    /// 画出当前画面里的底图。
    /// </summary>
    /// <param name="context">画图工具。</param>
    /// <param name="size">画面大小。</param>
    /// <param name="scale">比例：整个世界的宽度对应多少像素。</param>
    /// <param name="worldOrigin">画面左上角对应的世界坐标（整个世界是 0 到 1）。</param>
    public void Draw(DrawingContext context, Size size, double scale, Point worldOrigin)
    {
        // 选一个缩放级别，让瓦片画出来的大小最接近它本来的 256 像素，这样最清楚。
        int level = Math.Clamp((int)Math.Round(Math.Log2(scale / TileSize)), 0, MaxLevel);
        int tilesPerSide = 1 << level;

        // 一张瓦片在屏幕上画多大。
        double tileOnScreen = scale / tilesPerSide;

        // 画面覆盖了第几列到第几列、第几行到第几行。
        int firstX = Math.Max((int)Math.Floor(worldOrigin.X * tilesPerSide), 0);
        int firstY = Math.Max((int)Math.Floor(worldOrigin.Y * tilesPerSide), 0);
        int lastX = Math.Min((int)Math.Floor((worldOrigin.X + size.Width / scale) * tilesPerSide), tilesPerSide - 1);
        int lastY = Math.Min((int)Math.Floor((worldOrigin.Y + size.Height / scale) * tilesPerSide), tilesPerSide - 1);

        _frame++;
        for (int x = firstX; x <= lastX; x++)
        {
            for (int y = firstY; y <= lastY; y++)
            {
                // 这张瓦片在屏幕上的位置。宽高多加半个像素，相邻瓦片之间就不会露出缝。
                Rect target = new Rect(
                    ((double)x / tilesPerSide - worldOrigin.X) * scale,
                    ((double)y / tilesPerSide - worldOrigin.Y) * scale,
                    tileOnScreen + 0.5,
                    tileOnScreen + 0.5);

                if (_loaded.TryGetValue((level, x, y), out Bitmap? tile))
                {
                    _lastUsed[(level, x, y)] = _frame;
                    context.DrawImage(tile, target);
                    continue;
                }

                // 还没取到：去取，同时先用别的级别的瓦片顶上，画面就不会空着。
                Request(level, x, y);
                if (!DrawFromParent(context, level, x, y, target))
                {
                    DrawFromChildren(context, level, x, y, target);
                }
            }
        }

        DropLeastRecentlyUsed();
    }

    /// <summary>
    /// 用上一级（更粗）的瓦片里对应的那一块放大了顶上。刚放大时会用到。
    /// </summary>
    /// <param name="context">画图工具。</param>
    /// <param name="level">想要的瓦片的缩放级别。</param>
    /// <param name="x">想要的瓦片的列。</param>
    /// <param name="y">想要的瓦片的行。</param>
    /// <param name="target">它在屏幕上的位置。</param>
    /// <returns>找到了能顶替的瓦片并画了返回 true。</returns>
    private bool DrawFromParent(DrawingContext context, int level, int x, int y, Rect target)
    {
        // 往上找最多 5 级。上 steps 级的一张瓦片覆盖这一级的 2^steps × 2^steps 张。
        for (int steps = 1; steps <= 5 && level - steps >= 0; steps++)
        {
            int span = 1 << steps;
            (int, int, int) key = (level - steps, x / span, y / span);
            if (_loaded.TryGetValue(key, out Bitmap? parent))
            {
                // 我们要的这一张，是上级瓦片里第几列第几行的那一小块。
                double part = (double)TileSize / span;
                Rect source = new Rect((x % span) * part, (y % span) * part, part, part);
                context.DrawImage(parent, source, target);

                // 顶替别人也算用到了，这样它不会在还被需要的时候被清掉。
                _lastUsed[key] = _frame;
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 用下一级（更细）的四张瓦片缩小了拼起来顶上，有几张画几张。刚缩小时会用到。
    /// </summary>
    /// <param name="context">画图工具。</param>
    /// <param name="level">想要的瓦片的缩放级别。</param>
    /// <param name="x">想要的瓦片的列。</param>
    /// <param name="y">想要的瓦片的行。</param>
    /// <param name="target">它在屏幕上的位置。</param>
    private void DrawFromChildren(DrawingContext context, int level, int x, int y, Rect target)
    {
        double half = target.Width / 2;
        for (int dx = 0; dx < 2; dx++)
        {
            for (int dy = 0; dy < 2; dy++)
            {
                (int, int, int) key = (level + 1, x * 2 + dx, y * 2 + dy);
                if (_loaded.TryGetValue(key, out Bitmap? child))
                {
                    context.DrawImage(child, new Rect(target.X + dx * half, target.Y + dy * half, half, half));
                    _lastUsed[key] = _frame;
                }
            }
        }
    }

    /// <summary>
    /// 要求去取一张瓦片。已经在取了，或者刚失败过不久，就什么也不做。
    /// </summary>
    /// <param name="level">缩放级别。</param>
    /// <param name="x">列。</param>
    /// <param name="y">行。</param>
    private void Request(int level, int x, int y)
    {
        (int, int, int) key = (level, x, y);
        _wantedAt[key] = _frame;
        if (_loading.Contains(key))
        {
            return;
        }

        if (_failedAt.TryGetValue(key, out DateTime failed)
            && (DateTime.Now - failed).TotalSeconds < RetrySeconds)
        {
            return;
        }

        _loading.Add(key);
        _ = LoadAsync(level, x, y);
    }

    /// <summary>
    /// 在后台取一张瓦片：硬盘上有就读硬盘，没有就下载并存到硬盘。
    /// 用异步的写法是为了不让界面在等网络的时候卡住。
    /// </summary>
    /// <param name="level">缩放级别。</param>
    /// <param name="x">列。</param>
    /// <param name="y">行。</param>
    /// <returns>表示这次后台工作的任务。</returns>
    private async Task LoadAsync(int level, int x, int y)
    {
        try
        {
            string file = Path.Combine(_cacheDirectory, level.ToString(), x.ToString(), y + ".png");
            byte[] bytes;
            if (File.Exists(file))
            {
                bytes = await File.ReadAllBytesAsync(file);
            }
            else
            {
                await DownloadSlots.WaitAsync();
                try
                {
                    // 排队等了一阵，轮到这一张了。如果画面已经不需要它（比如连续滚了好几级，
                    // 中间那几级的瓦片早就用不上了），就不下载了，把位置让给现在要用的。
                    if (_frame - _wantedAt.GetValueOrDefault((level, x, y)) > 1)
                    {
                        _loading.Remove((level, x, y));
                        return;
                    }

                    string url = CartoKey == null
                        ? string.Format(OsmUrlTemplate, level, x, y)
                        : string.Format(CartoUrlTemplate, level, x, y, CartoKey);
                    bytes = await Http.GetByteArrayAsync(url);
                }
                finally
                {
                    DownloadSlots.Release();
                }

                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                await File.WriteAllBytesAsync(file, bytes);
            }

            // 硬盘上存的是下载来的原图。OpenStreetMap 的瓦片是浅色的，每次读进内存时调成深色；
            // CARTO 的本来就是深色，直接用。
            // 解码和调色放到后台线程去做，界面不会因此卡一下。
            Bitmap bitmap = await Task.Run(
                () => CartoKey == null ? Darken(bytes) : new Bitmap(new MemoryStream(bytes)));

            // 界面上的东西只能在界面线程里改，所以把“放进内存并重画”这一步交回界面线程去做。
            Dispatcher.UIThread.Post(() =>
            {
                _loading.Remove((level, x, y));
                _failedAt.Remove((level, x, y));
                _wantedAt.Remove((level, x, y));
                _loaded[(level, x, y)] = bitmap;
                _lastUsed[(level, x, y)] = _frame;
                _onTileReady();
            });
        }
        catch (Exception error) when (error is HttpRequestException or IOException or TaskCanceledException or InvalidDataException)
        {
            // 没有网络、服务器出错、硬盘写不了：这张瓦片先空着（或者由别的级别顶着），线路照样能看。
            // 记下失败的时间，过一会儿再画到它时会重试。
            Dispatcher.UIThread.Post(() =>
            {
                _loading.Remove((level, x, y));
                _failedAt[(level, x, y)] = DateTime.Now;
            });
        }
    }

    /// <summary>
    /// 把一张浅色的瓦片调成深色。Avalonia 自带的图片类不能改颜色，所以用底层的 Skia 画图库：
    /// 把原图画到一张新图上，画的时候套上颜色变换。
    /// </summary>
    /// <param name="pngBytes">下载来的瓦片（PNG 文件的内容）。</param>
    /// <returns>调成深色后的图片。</returns>
    /// <exception cref="InvalidDataException">内容不是一张能解码的图片时抛出。</exception>
    private static Bitmap Darken(byte[] pngBytes)
    {
        using SKBitmap? source = SKBitmap.Decode(pngBytes);
        if (source == null)
        {
            throw new InvalidDataException("瓦片不是有效的图片。");
        }

        using SKBitmap result = new SKBitmap(source.Width, source.Height);
        using (SKCanvas canvas = new SKCanvas(result))
        using (SKPaint paint = new SKPaint())
        {
            paint.ColorFilter = DarkFilter;
            canvas.DrawBitmap(source, 0, 0, paint);
        }

        // 新图重新编码成 PNG，交给 Avalonia 的图片类。
        using SKData encoded = result.Encode(SKEncodedImageFormat.Png, 100);
        return new Bitmap(encoded.AsStream());
    }

    /// <summary>
    /// 生成“浅色地图变深色”的颜色变换。它对每个像素的红、绿、蓝三个数做同一个线性运算，分三步：
    /// 一、明暗反转，但颜色的色调不变（白底变黑底，蓝色的水还是蓝的）；
    /// 二、把颜色调淡，地图只是背景，不能比线路抢眼；
    /// 三、整体压暗，并稍微偏蓝，和界面的深蓝色一致。
    /// </summary>
    /// <returns>颜色变换。</returns>
    private static SKColorFilter CreateDarkFilter()
    {
        // 第一步的矩阵。直接把颜色取反（1 - 颜色）会让色调也反过来（蓝变橙），
        // 再把色调转 180 度就转回来了；下面是“色调转 180 度”的标准矩阵，取反体现在后面的负号和 +1 上。
        double[,] hue =
        {
            { -0.574, 1.430, 0.144 },
            { 0.426, 0.430, 0.144 },
            { 0.426, 1.430, -0.856 },
        };

        // 第二步：每个颜色和它的灰度混合，saturation 是保留多少原来的颜色。
        const double saturation = 0.45;
        double[] gray = { 0.2126, 0.7152, 0.0722 };

        // 第三步：三个颜色各乘一个系数。蓝色的系数大一些，所以偏蓝。
        double[] brightness = { 0.52, 0.58, 0.78 };

        // 把三步合成一个 4 行 5 列的矩阵（Skia 要求的格式：每行是 红、绿、蓝、透明度 的系数和一个常数）。
        float[] matrix = new float[20];
        for (int row = 0; row < 3; row++)
        {
            for (int column = 0; column < 3; column++)
            {
                // 先算“第二步 × 第一步”的这一格。
                double mixed = 0;
                for (int k = 0; k < 3; k++)
                {
                    double desaturate = gray[k] * (1 - saturation) + (k == row ? saturation : 0);
                    mixed += desaturate * hue[k, column];
                }

                matrix[row * 5 + column] = (float)(-mixed * brightness[row]);
            }

            // 常数项：取反里的那个“1”，经过第二步还是 1，再乘第三步的系数。
            matrix[row * 5 + 4] = (float)brightness[row];
        }

        // 透明度不变。
        matrix[18] = 1;
        return SKColorFilter.CreateColorMatrix(matrix);
    }

    /// <summary>
    /// 内存里的瓦片太多时，把最久没用到的清掉，这一次重画用到的一张都不动。
    /// 清掉的在硬盘上还有，再用到时读回来很快。
    /// </summary>
    private void DropLeastRecentlyUsed()
    {
        if (_loaded.Count <= MaxTilesInMemory)
        {
            return;
        }

        // 这次重画没用到的瓦片，按上次用到的时间从早到晚排。
        List<(int Level, int X, int Y)> unused = _lastUsed
            .Where(entry => entry.Value < _frame)
            .OrderBy(entry => entry.Value)
            .Select(entry => entry.Key)
            .ToList();

        // 一次多清一些（清到上限的八成），免得每次重画都要清。
        int toDrop = _loaded.Count - MaxTilesInMemory * 8 / 10;
        foreach ((int Level, int X, int Y) key in unused.Take(toDrop))
        {
            _loaded[key].Dispose();
            _loaded.Remove(key);
            _lastUsed.Remove(key);
        }
    }

    /// <summary>
    /// 读取 CARTO 的密钥：先看环境变量 BUSROUTE_CARTO_KEY，再看程序旁边的 carto.key 文件。
    /// </summary>
    /// <returns>密钥；两处都没有时返回 null。</returns>
    private static string? ReadCartoKey()
    {
        string? key = Environment.GetEnvironmentVariable("BUSROUTE_CARTO_KEY");
        string file = Path.Combine(AppContext.BaseDirectory, CartoKeyFileName);
        if (string.IsNullOrWhiteSpace(key) && File.Exists(file))
        {
            key = File.ReadAllText(file);
        }

        return string.IsNullOrWhiteSpace(key) ? null : key.Trim();
    }

    /// <summary>
    /// 创建下载用的 HTTP 客户端。
    /// </summary>
    /// <returns>设置好超时和标识的客户端。</returns>
    private static HttpClient CreateHttpClient()
    {
        HttpClient client = new HttpClient();
        client.Timeout = TimeSpan.FromSeconds(15);

        // OpenStreetMap 的瓦片服务要求请求带上程序自己的标识，不能用默认的。
        client.DefaultRequestHeaders.UserAgent.ParseAdd("BusRouteCoursework/1.0");
        return client;
    }
}