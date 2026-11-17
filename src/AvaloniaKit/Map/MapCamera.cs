using System.Diagnostics;

using Avalonia;

namespace AvaloniaKit.Map;

/// <summary>
/// 地图的视野：决定“世界坐标里的哪一块画在屏幕上的哪里、画多大”。
/// <para>
/// 换算只有一个式子：屏幕 = 世界 × <see cref="Scale"/> + <see cref="Offset"/>。
/// 缩放就是改比例，拖动就是改偏移。世界坐标用什么单位都可以，比例和它配套就行。
/// </para>
/// <para>
/// 另外提供“飞过去”的动画（<see cref="FlyTo"/>）：两地离得远时先拉远、平移、再拉近，像导航软件那样。
/// 动画进行中，每一帧调用一次 <see cref="Advance"/>，它把比例和偏移推进到当前时刻。
/// </para>
/// </summary>
public sealed class MapCamera
{
    /// <summary>计时用的秒表，动画按它算进行到了哪里。</summary>
    private readonly Stopwatch _clock = Stopwatch.StartNew();

    /// <summary>正在进行的飞行动画；没有时为 null。</summary>
    private Flight? _flight;

    /// <summary>比例：世界坐标的 1 个单位对应多少像素。</summary>
    public double Scale { get; private set; } = 1;

    /// <summary>偏移：世界坐标原点画在屏幕上的位置。</summary>
    public Point Offset { get; private set; }

    /// <summary>比例的下限，缩放时不会比它更小。</summary>
    public double MinScale { get; set; } = double.Epsilon;

    /// <summary>比例的上限，缩放时不会比它更大。</summary>
    public double MaxScale { get; set; } = double.MaxValue;

    /// <summary>动画速度的倍数：2 表示用一半的时间飞完。</summary>
    public double Speed { get; set; } = 1;

    /// <summary>是否正在飞行。</summary>
    public bool IsFlying
    {
        get { return _flight != null; }
    }

    /// <summary>当前时刻（秒），动画都按它计时。</summary>
    public double Now
    {
        get { return _clock.Elapsed.TotalSeconds; }
    }

    /// <summary>
    /// 世界坐标 → 屏幕坐标。
    /// </summary>
    /// <param name="world">世界坐标。</param>
    /// <returns>屏幕坐标。</returns>
    public Point ToScreen(Point world)
    {
        return new Point(world.X * Scale + Offset.X, world.Y * Scale + Offset.Y);
    }

    /// <summary>
    /// 屏幕坐标 → 世界坐标。
    /// </summary>
    /// <param name="screen">屏幕坐标。</param>
    /// <returns>世界坐标。</returns>
    public Point ToWorld(Point screen)
    {
        return new Point((screen.X - Offset.X) / Scale, (screen.Y - Offset.Y) / Scale);
    }

    /// <summary>
    /// 直接设置比例和偏移，正在进行的飞行停下。
    /// </summary>
    /// <param name="scale">比例。</param>
    /// <param name="offset">偏移。</param>
    public void Set(double scale, Point offset)
    {
        _flight = null;
        Scale = Math.Clamp(scale, MinScale, MaxScale);
        Offset = offset;
    }

    /// <summary>
    /// 立即把视野移到：世界坐标 <paramref name="world"/> 落在屏幕上的 <paramref name="anchor"/>，比例是 <paramref name="scale"/>。
    /// </summary>
    /// <param name="world">世界坐标。</param>
    /// <param name="scale">比例。</param>
    /// <param name="anchor">屏幕上的位置。</param>
    public void CenterOn(Point world, double scale, Point anchor)
    {
        scale = Math.Clamp(scale, MinScale, MaxScale);
        Set(scale, new Point(anchor.X - world.X * scale, anchor.Y - world.Y * scale));
    }

    /// <summary>
    /// 以屏幕上的某一点为中心缩放（滚轮缩放用）：这一点下面的地方，缩放前后在屏幕上的位置不变。
    /// </summary>
    /// <param name="cursor">缩放中心在屏幕上的位置。</param>
    /// <param name="factor">放大的倍数，小于 1 是缩小。</param>
    public void ZoomAbout(Point cursor, double factor)
    {
        double newScale = Math.Clamp(Scale * factor, MinScale, MaxScale);
        factor = newScale / Scale;

        // 屏幕 = 世界 × 比例 + 偏移，比例乘了 factor，要让 cursor 处的世界坐标不变，解出新的偏移。
        Set(newScale, new Point(cursor.X - (cursor.X - Offset.X) * factor, cursor.Y - (cursor.Y - Offset.Y) * factor));
    }

    /// <summary>
    /// 停止正在进行的飞行（比如用户自己拖动了地图）。
    /// </summary>
    public void Stop()
    {
        _flight = null;
    }

    /// <summary>
    /// 开始飞向目标：结束时，世界坐标 <paramref name="world"/> 落在屏幕上的 <paramref name="anchor"/>，比例是 <paramref name="scale"/>。
    /// </summary>
    /// <param name="world">目标的世界坐标。</param>
    /// <param name="scale">目标比例。</param>
    /// <param name="anchor">目标落在屏幕上的哪里，一般是可用区域的正中。</param>
    /// <param name="screenful">“一屏”有多远（像素）。两地在屏幕上相距超过一屏，中途就要拉远。</param>
    /// <returns>开始了动画返回 true；本来就在目标位置时直接到位，返回 false。</returns>
    public bool FlyTo(Point world, double scale, Point anchor, double screenful)
    {
        scale = Math.Clamp(scale, MinScale, MaxScale);

        // 现在落在 anchor 上的是世界上的哪个点。
        Point startWorld = ToWorld(anchor);

        // 缩放用“级别”（比例的以 2 为底的对数）来插值，每一级看起来变化一样大。
        double startLevel = Math.Log2(Scale);
        double endLevel = Math.Log2(scale);

        // 两地在屏幕上相距多远（按两个比例里较小的那个算）。超过一屏就先拉远：
        // 每拉远一级，屏幕上的距离减半，所以要拉远 log2(距离 ÷ 一屏) 级，最多 5 级。
        Vector gap = world - startWorld;
        double pixels = Math.Sqrt(gap.X * gap.X + gap.Y * gap.Y) * Math.Min(Scale, scale);
        double dip = pixels > screenful ? Math.Min(Math.Log2(pixels / screenful), 5) : 0;

        if (pixels < 2 && Math.Abs(endLevel - startLevel) < 0.01)
        {
            CenterOn(world, scale, anchor);
            return false;
        }

        // 缩放变化越大、拉远得越多，动画越长，但有上下限。
        double duration = Math.Clamp(0.45 + 0.18 * Math.Abs(endLevel - startLevel) + 0.3 * dip, 0.45, 1.8);
        _flight = new Flight(Now, duration / Math.Max(Speed, 0.1), anchor, startWorld, world, startLevel, endLevel, dip);
        return true;
    }

    /// <summary>
    /// 把飞行动画推进到当前时刻。每一帧调用一次。
    /// </summary>
    /// <returns>动画还没结束返回 true。</returns>
    public bool Advance()
    {
        if (_flight == null)
        {
            return false;
        }

        Flight flight = _flight;
        double t = (Now - flight.StartTime) / flight.Duration;
        if (t >= 1)
        {
            t = 1;
            _flight = null;
        }

        double progress = Easing.CubicInOut(t);
        double scale = Math.Pow(2, flight.LevelAt(progress));
        double travel = flight.TravelAt(progress);
        Point world = flight.StartWorld + (flight.EndWorld - flight.StartWorld) * travel;

        // 让这个世界坐标落在固定点上。
        Scale = scale;
        Offset = new Point(flight.Anchor.X - world.X * scale, flight.Anchor.Y - world.Y * scale);
        return _flight != null;
    }

    /// <summary>
    /// 一段飞行动画需要记住的东西：从哪到哪、多长时间、中途拉远多少。
    /// </summary>
    private sealed class Flight
    {
        /// <summary>把整段动画分成多少小份来算“走了多远”。</summary>
        private const int Steps = 64;

        /// <summary>进度每到一小份的末尾时，已经走完全程的几分之几。</summary>
        private readonly double[] _travel = new double[Steps + 1];

        /// <summary>
        /// 创建一段飞行动画。
        /// </summary>
        /// <param name="startTime">开始的时刻（秒）。</param>
        /// <param name="duration">时长（秒）。</param>
        /// <param name="anchor">屏幕上的固定点。</param>
        /// <param name="startWorld">开始时落在固定点上的世界坐标。</param>
        /// <param name="endWorld">结束时落在固定点上的世界坐标。</param>
        /// <param name="startLevel">开始时的缩放（比例的以 2 为底的对数）。</param>
        /// <param name="endLevel">结束时的缩放。</param>
        /// <param name="dip">中途额外拉远多少级。</param>
        public Flight(
            double startTime,
            double duration,
            Point anchor,
            Point startWorld,
            Point endWorld,
            double startLevel,
            double endLevel,
            double dip)
        {
            StartTime = startTime;
            Duration = duration;
            Anchor = anchor;
            StartWorld = startWorld;
            EndWorld = endWorld;
            StartLevel = startLevel;
            EndLevel = endLevel;
            Dip = dip;

            // 要让画面看起来匀速移动：放得很大的时候，世界坐标每一步只能走一点点；
            // 拉远了的时候可以走一大步。所以每一小份走的距离和“1 ÷ 比例”成正比。
            // 先把每一小份的“1 ÷ 比例”累加起来，最后都除以总和，得到“走完了几分之几”。
            for (int i = 1; i <= Steps; i++)
            {
                double middle = (i - 0.5) / Steps;
                _travel[i] = _travel[i - 1] + Math.Pow(2, -LevelAt(middle));
            }

            for (int i = 1; i <= Steps; i++)
            {
                _travel[i] /= _travel[Steps];
            }
        }

        /// <summary>开始的时刻（秒）。</summary>
        public double StartTime { get; }

        /// <summary>时长（秒）。</summary>
        public double Duration { get; }

        /// <summary>屏幕上的固定点。</summary>
        public Point Anchor { get; }

        /// <summary>开始时落在固定点上的世界坐标。</summary>
        public Point StartWorld { get; }

        /// <summary>结束时落在固定点上的世界坐标。</summary>
        public Point EndWorld { get; }

        /// <summary>开始时的缩放。</summary>
        public double StartLevel { get; }

        /// <summary>结束时的缩放。</summary>
        public double EndLevel { get; }

        /// <summary>中途额外拉远多少级。</summary>
        public double Dip { get; }

        /// <summary>
        /// 进度为 progress 时的缩放：从开始的级别均匀变到结束的级别，
        /// 再减去一个“中间最大、两头为零”的量（正弦曲线的前半个周期），就是中途拉远的效果。
        /// </summary>
        /// <param name="progress">进度，0 到 1。</param>
        /// <returns>缩放（比例的以 2 为底的对数）。</returns>
        public double LevelAt(double progress)
        {
            return StartLevel + (EndLevel - StartLevel) * progress - Dip * Math.Sin(Math.PI * progress);
        }

        /// <summary>
        /// 进度为 progress 时已经走完全程的几分之几：在预先算好的表里查，两格之间按比例取。
        /// </summary>
        /// <param name="progress">进度，0 到 1。</param>
        /// <returns>0 到 1。</returns>
        public double TravelAt(double progress)
        {
            double position = Math.Clamp(progress, 0, 1) * Steps;
            int index = Math.Min((int)position, Steps - 1);
            return _travel[index] + (_travel[index + 1] - _travel[index]) * (position - index);
        }
    }
}