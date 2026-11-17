using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;

namespace AvaloniaKit.Floating;

/// <summary>
/// 放 <see cref="FloatingWindow"/> 的容器：铺满大窗口，空白的地方不挡鼠标（下面的地图照样能拖）。
/// 它负责把每个小窗口摆在该在的位置，并保证小窗口不会被拖出去、大窗口缩小时自动推回来。
/// <para>
/// 每次摆完，如果打开着的小窗口占的地方变了，就发出 <see cref="AreasChanged"/>：
/// 下面的内容可以据此在小窗口后面画毛玻璃、对准内容时避开它们（见 <see cref="LargestFreeArea"/>）。
/// </para>
/// </summary>
public class FloatingHost : Panel
{
    /// <summary>小窗口和大窗口边缘至少留多远。</summary>
    private const double EdgeGap = 8;

    /// <summary>上一次报告的各小窗口占的地方。</summary>
    private List<Rect> _areas = new List<Rect>();

    /// <summary>打开着的小窗口占的地方变了（移动、打开、关闭、大小变化）。参数是每个小窗口的范围。</summary>
    public event Action<IReadOnlyList<Rect>>? AreasChanged;

    /// <summary>打开着的小窗口各占的地方（容器里的坐标）。</summary>
    public IReadOnlyList<Rect> Areas
    {
        get { return _areas; }
    }

    /// <summary>
    /// 在一块区域里避开一些障碍物（比如浮在上面的面板），找一块尽量大的、不被挡住的矩形。
    /// <para>
    /// 做法：障碍物一个一个处理。挡到了，就看从它的左、右、上、下哪一边切开，剩下的面积最大，就留哪一块。
    /// 不是最优解，但对“几块面板浮在边上”这种情况够用，而且简单好懂。切完太小的（宽或高不到 minSize）不切，宁可被挡一点。
    /// </para>
    /// </summary>
    /// <param name="area">原来的区域。</param>
    /// <param name="obstacles">障碍物。</param>
    /// <param name="minSize">切完以后宽和高至少要留多少。</param>
    /// <returns>没被挡住的区域。</returns>
    public static Rect LargestFreeArea(Rect area, IEnumerable<Rect> obstacles, double minSize = 100)
    {
        foreach (Rect obstacle in obstacles)
        {
            if (!area.Intersects(obstacle))
            {
                continue;
            }

            Rect[] choices =
            {
                new Rect(area.Left, area.Top, obstacle.Left - area.Left, area.Height),
                new Rect(obstacle.Right, area.Top, area.Right - obstacle.Right, area.Height),
                new Rect(area.Left, area.Top, area.Width, obstacle.Top - area.Top),
                new Rect(area.Left, obstacle.Bottom, area.Width, area.Bottom - obstacle.Bottom),
            };
            Rect best = choices
                .Where(choice => choice.Width >= minSize && choice.Height >= minSize)
                .OrderByDescending(choice => choice.Width * choice.Height)
                .FirstOrDefault();
            if (best.Width > 0)
            {
                area = best;
            }
        }

        return area;
    }

    /// <summary>
    /// 量大小：每个小窗口最大不超过大窗口（减去边距），内容多的可以在里面滚动。自己铺满给的地方。
    /// </summary>
    /// <param name="availableSize">给的地方。</param>
    /// <returns>要的大小。</returns>
    protected override Size MeasureOverride(Size availableSize)
    {
        Size limit = new Size(
            Math.Max(availableSize.Width - (2 * EdgeGap), 0),
            Math.Max(availableSize.Height - (2 * EdgeGap), 0));
        foreach (Control child in Children)
        {
            child.Measure(limit);
        }

        return new Size(
            double.IsInfinity(availableSize.Width) ? 0 : availableSize.Width,
            double.IsInfinity(availableSize.Height) ? 0 : availableSize.Height);
    }

    /// <summary>
    /// 摆位置：拖过的放在拖到的地方；没摆过的按对齐方式和外边距摆，如果会压住已经打开的小窗口，就往旁边让开。
    /// 都限制在大窗口里面。
    /// <para>
    /// 没摆过的小窗口第一次摆好以后，就把位置记进 <see cref="FloatingWindow.Position"/>，之后一直待在那里，
    /// 不会因为别的窗口开开关关而跳来跳去。按层次从低到高摆：先打开的先占位置，后打开的让开。
    /// </para>
    /// </summary>
    /// <param name="finalSize">自己的大小。</param>
    /// <returns>自己的大小。</returns>
    protected override Size ArrangeOverride(Size finalSize)
    {
        List<Rect> placed = new List<Rect>();
        foreach (Control child in Children.OrderBy(child => child.ZIndex))
        {
            Size size = child.DesiredSize;
            Point position;
            if (child is FloatingWindow { Position: Point dragged })
            {
                position = dragged;
            }
            else
            {
                position = Aligned(child, size, finalSize);
                if (child.IsVisible)
                {
                    position = AvoidOthers(child, position, size, placed);
                }
            }

            // 推回大窗口里面：右边、下边先推，再保证左上角不出去（窗口比大窗口还大时，左上角优先）。
            double x = Math.Max(Math.Min(position.X, finalSize.Width - size.Width - EdgeGap), EdgeGap);
            double y = Math.Max(Math.Min(position.Y, finalSize.Height - size.Height - EdgeGap), EdgeGap);
            Rect rect = new Rect(new Point(x, y), size);
            child.Arrange(rect);

            if (child.IsVisible)
            {
                placed.Add(rect);

                // 第一次摆好（而且大窗口已经有大小了）：记住位置。推迟到这一轮布局结束后再改，免得布局中途又触发布局。
                if (child is FloatingWindow { Position: null } window && finalSize.Width > 0 && finalSize.Height > 0)
                {
                    Point fixedPosition = rect.Position;
                    Dispatcher.UIThread.Post(() => window.Position ??= fixedPosition);
                }
            }
        }

        ReportAreas();
        return finalSize;
    }

    /// <summary>
    /// 新打开的小窗口如果会压住已经摆好的小窗口，就沿着水平方向让开：靠右对齐的往左让，否则往右让，直到不再重叠。
    /// </summary>
    /// <param name="child">小窗口。</param>
    /// <param name="position">按对齐方式算出的位置。</param>
    /// <param name="size">它要的大小（含外边距）。</param>
    /// <param name="placed">已经摆好的小窗口占的地方。</param>
    /// <returns>让开以后的位置。</returns>
    private static Point AvoidOthers(Control child, Point position, Size size, List<Rect> placed)
    {
        bool toLeft = child.HorizontalAlignment == HorizontalAlignment.Right;
        for (int attempt = 0; attempt < placed.Count; attempt++)
        {
            Rect rect = new Rect(position, size);
            Rect? hit = placed.Where(other => other.Intersects(rect)).Cast<Rect?>().FirstOrDefault();
            if (hit is not Rect other)
            {
                break;
            }

            position = new Point(toLeft ? other.Left - size.Width : other.Right, position.Y);
        }

        return position;
    }

    /// <summary>
    /// 没拖过的小窗口按对齐方式摆在哪（左上角，含外边距）。
    /// </summary>
    /// <param name="child">小窗口。</param>
    /// <param name="size">它要的大小（含外边距）。</param>
    /// <param name="space">容器的大小。</param>
    /// <returns>左上角的位置。</returns>
    private static Point Aligned(Control child, Size size, Size space)
    {
        double x = child.HorizontalAlignment switch
        {
            HorizontalAlignment.Right => space.Width - size.Width,
            HorizontalAlignment.Center => (space.Width - size.Width) / 2,
            _ => 0,
        };
        double y = child.VerticalAlignment switch
        {
            VerticalAlignment.Bottom => space.Height - size.Height,
            VerticalAlignment.Center => (space.Height - size.Height) / 2,
            _ => 0,
        };
        return new Point(x, y);
    }

    /// <summary>
    /// 打开着的小窗口占的地方变了就发出 <see cref="AreasChanged"/>。
    /// 推迟到这一轮布局结束后再发，免得收到通知的一方在布局中途又改布局。
    /// </summary>
    private void ReportAreas()
    {
        List<Rect> areas = Children.Where(child => child.IsVisible).Select(child => child.Bounds).ToList();
        if (areas.SequenceEqual(_areas))
        {
            return;
        }

        _areas = areas;
        Dispatcher.UIThread.Post(() => AreasChanged?.Invoke(areas));
    }
}