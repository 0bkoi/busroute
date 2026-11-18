using System.ComponentModel;
using System.Globalization;
using System.Reflection;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Data.Converters;
using Avalonia.Layout;

namespace AvaloniaKit.Settings;

/// <summary>
/// 设置面板：给它一个设置对象（<see cref="Source"/>），它把对象里标了 <see cref="SettingAttribute"/> 的属性
/// 按组排好，每一项自动生成对应的控件，并和属性双向绑定。
/// <para>
/// 新增一个设置项只要在设置类里加一个带标注的属性，界面不用改。
/// </para>
/// <para>
/// 外观由使用它的程序用样式决定。生成的控件带有这些类名：
/// 组标题是 <c>TextBlock.group</c>，每组是 <c>Grid.settings</c>，名字是 <c>TextBlock.setting</c>，
/// 当前值是 <c>TextBlock.value</c>，“恢复默认”是 <c>Button.link</c>。
/// </para>
/// </summary>
public class SettingsPanel : StackPanel
{
    /// <summary>要编辑的设置对象。</summary>
    public static readonly StyledProperty<object?> SourceProperty =
        AvaloniaProperty.Register<SettingsPanel, object?>(nameof(Source));

    /// <summary>最下面“恢复默认”链接的文字；为空就不显示这个链接。</summary>
    public static readonly StyledProperty<string> ResetTextProperty =
        AvaloniaProperty.Register<SettingsPanel, string>(nameof(ResetText), "恢复默认");

    /// <summary>左边名字那一列的宽度。</summary>
    public static readonly StyledProperty<double> LabelWidthProperty =
        AvaloniaProperty.Register<SettingsPanel, double>(nameof(LabelWidth), 100);

    /// <summary>
    /// 创建设置面板。
    /// </summary>
    public SettingsPanel()
    {
        Spacing = 2;
    }

    /// <summary>要编辑的设置对象。换了对象，面板会重新生成。</summary>
    public object? Source
    {
        get { return GetValue(SourceProperty); }
        set { SetValue(SourceProperty, value); }
    }

    /// <summary>“恢复默认”链接的文字；为空就不显示。</summary>
    public string ResetText
    {
        get { return GetValue(ResetTextProperty); }
        set { SetValue(ResetTextProperty, value); }
    }

    /// <summary>左边名字那一列的宽度。</summary>
    public double LabelWidth
    {
        get { return GetValue(LabelWidthProperty); }
        set { SetValue(LabelWidthProperty, value); }
    }

    /// <summary>
    /// 把一个设置对象里所有带标注的属性恢复成默认值：新建一个同类型的对象，把它的值抄过来。
    /// 设置类要有无参构造函数。
    /// </summary>
    /// <param name="settings">设置对象。</param>
    public static void ResetToDefaults(object settings)
    {
        object defaults = Activator.CreateInstance(settings.GetType())!;
        foreach ((PropertyInfo property, SettingAttribute _) in SettingProperties(settings.GetType()))
        {
            property.SetValue(settings, property.GetValue(defaults));
        }
    }

    /// <summary>
    /// 某个属性变了：设置对象或者名字列宽变了，就重新生成。
    /// </summary>
    /// <param name="change">变化的内容。</param>
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SourceProperty || change.Property == ResetTextProperty || change.Property == LabelWidthProperty)
        {
            Rebuild();
        }
    }

    /// <summary>
    /// 一个类型里所有带标注的可读写属性，按在代码里写的先后顺序。
    /// </summary>
    /// <param name="type">设置类。</param>
    /// <returns>属性和它的标注。</returns>
    private static List<(PropertyInfo Property, SettingAttribute Setting)> SettingProperties(Type type)
    {
        return type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(property => property.CanRead && property.CanWrite)
            .Select(property => (Property: property, Setting: property.GetCustomAttribute<SettingAttribute>()))
            .Where(item => item.Setting != null)
            .OrderBy(item => item.Property.MetadataToken)
            .Select(item => (item.Property, item.Setting!))
            .ToList();
    }

    /// <summary>
    /// 按设置对象重新生成全部控件：每遇到一个新组名，先放一个小标题，再放这一组的表格。
    /// </summary>
    private void Rebuild()
    {
        Children.Clear();
        if (Source == null)
        {
            return;
        }

        Grid? grid = null;
        string group = "";
        foreach ((PropertyInfo property, SettingAttribute setting) in SettingProperties(Source.GetType()))
        {
            if (grid == null || setting.Group != group)
            {
                group = setting.Group;
                Children.Add(new TextBlock { Text = group, Classes = { "group" } });
                grid = new Grid { ColumnDefinitions = new ColumnDefinitions($"{LabelWidth.ToString(CultureInfo.InvariantCulture)},*,Auto"), Classes = { "settings" } };
                Children.Add(grid);
            }

            AddRow(grid, property, setting);
        }

        if (!string.IsNullOrEmpty(ResetText))
        {
            object source = Source;
            Button reset = new Button
            {
                Content = ResetText,
                Classes = { "link" },
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 8, 0, 0),
            };
            reset.Click += (sender, e) => ResetToDefaults(source);
            Children.Add(reset);
        }
    }

    /// <summary>
    /// 在表格里加一行：左边名字，中间控件，右边当前值（只有滑块有）。
    /// </summary>
    /// <param name="grid">这一组的表格。</param>
    /// <param name="property">设置项对应的属性。</param>
    /// <param name="setting">它的标注。</param>
    private void AddRow(Grid grid, PropertyInfo property, SettingAttribute setting)
    {
        int row = grid.RowDefinitions.Count;
        grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));

        TextBlock label = new TextBlock { Text = setting.Label, Classes = { "setting" } };
        Grid.SetRow(label, row);
        grid.Children.Add(label);

        Control editor = CreateEditor(property, setting, out TextBlock? value);
        Grid.SetRow(editor, row);
        Grid.SetColumn(editor, 1);
        grid.Children.Add(editor);

        if (value != null)
        {
            Grid.SetRow(value, row);
            Grid.SetColumn(value, 2);
            grid.Children.Add(value);
        }
        else
        {
            // 没有当前值的控件（开关、下拉框）占满后两列，右边和数值对齐。
            Grid.SetColumnSpan(editor, 2);
        }

        if (setting.Tip.Length > 0)
        {
            ToolTip.SetTip(label, setting.Tip);
            ToolTip.SetTip(editor, setting.Tip);
        }

        if (setting.EnabledBy.Length > 0)
        {
            editor.Bind(IsEnabledProperty, Bind(setting.EnabledBy, BindingMode.OneWay));
        }
    }

    /// <summary>
    /// 按属性的类型生成控件并绑定：bool 是开关，枚举是下拉框，字符串是输入框，数字是滑块。
    /// </summary>
    /// <param name="property">属性。</param>
    /// <param name="setting">标注。</param>
    /// <param name="value">滑块右边显示当前值的文字；其他控件没有，是 null。</param>
    /// <returns>控件。</returns>
    private Control CreateEditor(PropertyInfo property, SettingAttribute setting, out TextBlock? value)
    {
        value = null;
        Type type = property.PropertyType;

        if (type == typeof(bool))
        {
            ToggleSwitch toggle = new ToggleSwitch();
            toggle.Bind(ToggleSwitch.IsCheckedProperty, Bind(property.Name, BindingMode.TwoWay));
            return toggle;
        }

        if (type.IsEnum)
        {
            ComboBox combo = new ComboBox { ItemsSource = Enum.GetValues(type), HorizontalAlignment = HorizontalAlignment.Stretch };
            combo.Bind(ComboBox.SelectedItemProperty, Bind(property.Name, BindingMode.TwoWay));
            return combo;
        }

        if (type == typeof(string))
        {
            TextBox text = new TextBox { HorizontalAlignment = HorizontalAlignment.Stretch };
            Binding binding = Bind(property.Name, BindingMode.TwoWay);
            binding.UpdateSourceTrigger = UpdateSourceTrigger.LostFocus;
            text.Bind(TextBox.TextProperty, binding);
            return text;
        }

        // 数字：滑块。整数属性不填格子大小时按 1，并且只能停在格子上。
        bool isInteger = type == typeof(int) || type == typeof(long);
        double step = setting.Step > 0 ? setting.Step : isInteger ? 1 : 0;
        Slider slider = new Slider { Minimum = setting.Min, Maximum = setting.Max };
        if (step > 0)
        {
            slider.TickFrequency = step;
            slider.IsSnapToTickEnabled = true;
        }

        slider.Bind(Slider.ValueProperty, Bind(property.Name, BindingMode.TwoWay));

        string format = setting.Format.Length > 0 ? setting.Format : isInteger ? "0" : "0.##";
        string unit = setting.Unit.Length > 0 ? " " + setting.Unit : "";
        value = new TextBlock { Classes = { "value" } };
        value.Bind(TextBlock.TextProperty, new Binding(property.Name)
        {
            Source = Source,
            Mode = BindingMode.OneWay,
            Converter = new FuncValueConverter<object?, string>(number =>
                Convert.ToDouble(number, CultureInfo.InvariantCulture).ToString(format, CultureInfo.CurrentCulture) + unit),
        });
        return slider;
    }

    /// <summary>
    /// 绑定到设置对象的某个属性。
    /// </summary>
    /// <param name="name">属性名。</param>
    /// <param name="mode">绑定方向。</param>
    /// <returns>绑定。</returns>
    private Binding Bind(string name, BindingMode mode)
    {
        return new Binding(name) { Source = Source, Mode = mode };
    }
}