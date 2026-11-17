using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Metadata;
using Avalonia.VisualTree;

namespace AvaloniaKit.Floating;

/// <summary>
/// 浮在大窗口里的小窗口：按住标题栏可以拖动，右上角 ✕ 关闭（就是把 <see cref="Visual.IsVisible"/> 设成 false，
/// 可以双向绑定到界面模型上的“是否打开”）。点一下或者刚打开时，它会跑到其他小窗口的前面。
/// <para>
/// 要放在 <see cref="FloatingHost"/> 里：由它决定位置，并保证小窗口不会被拖出大窗口。
/// 第一次出现时的位置按 <see cref="Layoutable.HorizontalAlignment"/>、<see cref="Layoutable.VerticalAlignment"/> 和
/// <see cref="Layoutable.Margin"/> 摆，拖过以后就停在拖到的地方（<see cref="Position"/>）。
/// </para>
/// <para>
/// 外观由使用它的程序用样式决定：它本身是一个 Border（样式里按 Border 写就行，比如 <c>Border.glass</c>）。
/// 标题是 <c>TextBlock.title</c>，关闭按钮是 <c>Button.close</c>，标题栏是 <c>DockPanel.titlebar</c>。
/// 垫在内容下面的一层（比如半透明底色）放进 <see cref="Underlay"/>。
/// </para>
/// </summary>
public class FloatingWindow : Border
{
    /// <summary>标题。</summary>
    public static readonly StyledProperty<string> TitleProperty =
        AvaloniaProperty.Register<FloatingWindow, string>(nameof(Title), "");

    /// <summary>内容。</summary>
    public static readonly StyledProperty<object?> BodyProperty =
        AvaloniaProperty.Register<FloatingWindow, object?>(nameof(Body));

    /// <summary>垫在标题栏和内容下面、铺满整个小窗口的一层，比如半透明的底色。</summary>
    public static readonly StyledProperty<Control?> UnderlayProperty =
        AvaloniaProperty.Register<FloatingWindow, Control?>(nameof(Underlay));

    /// <summary>拖到的位置（在 <see cref="FloatingHost"/> 里的左上角，含外边距）；还没拖过时为 null。</summary>
    public static readonly StyledProperty<Point?> PositionProperty =
        AvaloniaProperty.Register<FloatingWindow, Point?>(nameof(Position));

    /// <summary>所有小窗口共用的计数：谁最后被点，谁的层次就最高。</summary>
    private static int _topZIndex = 1;

    /// <summary>垫底那一层的容器。</summary>
    private readonly Panel _root;

    /// <summary>内容的容器。</summary>
    private readonly ContentPresenter _body;

    /// <summary>开始拖动时鼠标在 <see cref="FloatingHost"/> 里的位置；没在拖时为 null。</summary>
    private Point? _dragStart;

    /// <summary>开始拖动时小窗口的位置。</summary>
    private Point _positionAtDragStart;

    /// <summary>
    /// 创建小窗口：上面一行是标题栏（标题、关闭按钮），下面是内容。
    /// </summary>
    public FloatingWindow()
    {
        TextBlock title = new TextBlock { Classes = { "title" }, VerticalAlignment = VerticalAlignment.Center };
        title.Bind(TextBlock.TextProperty, this.GetObservable(TitleProperty));

        Button close = new Button { Content = "✕", Classes = { "close" } };
        close.Click += (sender, e) => IsVisible = false;
        DockPanel.SetDock(close, Dock.Right);

        // 标题栏要有背景（哪怕是透明的）才能在空白处按住拖动。
        DockPanel titleBar = new DockPanel
        {
            Classes = { "titlebar" },
            Background = Avalonia.Media.Brushes.Transparent,
            Cursor = new Cursor(StandardCursorType.SizeAll),
        };
        titleBar.Children.Add(close);
        titleBar.Children.Add(title);
        titleBar.PointerPressed += OnTitlePressed;
        titleBar.PointerMoved += OnTitleMoved;
        titleBar.PointerReleased += OnTitleReleased;
        titleBar.PointerCaptureLost += (sender, e) => _dragStart = null;
        DockPanel.SetDock(titleBar, Dock.Top);

        _body = new ContentPresenter();
        DockPanel layout = new DockPanel();
        layout.Children.Add(titleBar);
        layout.Children.Add(_body);

        _root = new Panel();
        _root.Children.Add(layout);
        Child = _root;

        // 在窗口里任何地方按下鼠标，都先让它到最前面（隧道方式：比里面的控件先收到）。
        AddHandler(PointerPressedEvent, (sender, e) => BringToFront(), RoutingStrategies.Tunnel, true);
    }

    /// <summary>标题。</summary>
    public string Title
    {
        get { return GetValue(TitleProperty); }
        set { SetValue(TitleProperty, value); }
    }

    /// <summary>内容。在布局文件里直接写在标签中间的就是它。</summary>
    [Content]
    public object? Body
    {
        get { return GetValue(BodyProperty); }
        set { SetValue(BodyProperty, value); }
    }

    /// <summary>垫在标题栏和内容下面、铺满整个小窗口的一层。</summary>
    public Control? Underlay
    {
        get { return GetValue(UnderlayProperty); }
        set { SetValue(UnderlayProperty, value); }
    }

    /// <summary>拖到的位置（在 <see cref="FloatingHost"/> 里的左上角，含外边距）；还没拖过时为 null。</summary>
    public Point? Position
    {
        get { return GetValue(PositionProperty); }
        set { SetValue(PositionProperty, value); }
    }

    /// <summary>样式按 Border 来找，程序里给 Border 写的样式（比如毛玻璃）对它也有效。</summary>
    protected override Type StyleKeyOverride
    {
        get { return typeof(Border); }
    }

    /// <summary>
    /// 放到其他小窗口的前面。
    /// </summary>
    public void BringToFront()
    {
        if (ZIndex != _topZIndex)
        {
            ZIndex = ++_topZIndex;
        }
    }

    /// <summary>
    /// 某个属性变了：内容、垫底层换了就换上去；刚打开时到最前面；位置变了让容器重新摆。
    /// </summary>
    /// <param name="change">变化的内容。</param>
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == BodyProperty)
        {
            _body.Content = Body;
        }
        else if (change.Property == UnderlayProperty)
        {
            if (change.OldValue is Control old)
            {
                _root.Children.Remove(old);
            }

            if (Underlay != null)
            {
                _root.Children.Insert(0, Underlay);
            }
        }
        else if (change.Property == IsVisibleProperty && IsVisible)
        {
            BringToFront();
        }
        else if (change.Property == PositionProperty)
        {
            (Parent as Layoutable)?.InvalidateArrange();
        }
    }

    /// <summary>
    /// 在标题栏上按下左键：开始拖动。
    /// </summary>
    /// <param name="sender">标题栏。</param>
    /// <param name="e">鼠标事件。</param>
    private void OnTitlePressed(object? sender, PointerPressedEventArgs e)
    {
        if (Parent is not Visual host || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        // 按下的是关闭按钮就不拖。
        if (e.Source is Visual source && source.FindAncestorOfType<Button>(true) != null)
        {
            return;
        }

        _dragStart = e.GetPosition(host);
        _positionAtDragStart = new Point(Bounds.X - Margin.Left, Bounds.Y - Margin.Top);
        e.Pointer.Capture(sender as IInputElement);
        e.Handled = true;
    }

    /// <summary>
    /// 拖动中：按鼠标移动的距离挪窗口。超出大窗口的部分由 <see cref="FloatingHost"/> 推回来。
    /// </summary>
    /// <param name="sender">标题栏。</param>
    /// <param name="e">鼠标事件。</param>
    private void OnTitleMoved(object? sender, PointerEventArgs e)
    {
        if (_dragStart is Point start && Parent is Visual host)
        {
            Position = _positionAtDragStart + (e.GetPosition(host) - start);
        }
    }

    /// <summary>
    /// 松开鼠标：拖动结束。
    /// </summary>
    /// <param name="sender">标题栏。</param>
    /// <param name="e">鼠标事件。</param>
    private void OnTitleReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_dragStart != null)
        {
            _dragStart = null;
            e.Pointer.Capture(null);
        }
    }
}