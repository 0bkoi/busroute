namespace AvaloniaKit.Settings;

/// <summary>
/// 标在设置类的属性上，说明这一项在 <see cref="SettingsPanel"/> 里怎么显示：
/// 属于哪一组、叫什么名字、数字的范围和单位。没有这个标注的属性不显示。
/// <para>
/// 例：<c>[Setting("步行", "每段不超过", Min = 0, Max = 1000, Step = 100, Unit = "米")]</c>
/// </para>
/// <para>
/// 控件按属性的类型决定：bool 是开关，数字是滑块（右边显示当前值），枚举是下拉框，字符串是输入框。
/// </para>
/// </summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class SettingAttribute : Attribute
{
    /// <summary>
    /// 标注一个设置项。
    /// </summary>
    /// <param name="group">所属的组。相邻且组名相同的项放在同一个小标题下面。</param>
    /// <param name="label">左边显示的名字。</param>
    public SettingAttribute(string group, string label)
    {
        Group = group;
        Label = label;
    }

    /// <summary>所属的组，显示成小标题。</summary>
    public string Group { get; }

    /// <summary>左边显示的名字。</summary>
    public string Label { get; }

    /// <summary>滑块的最小值。</summary>
    public double Min { get; set; }

    /// <summary>滑块的最大值。</summary>
    public double Max { get; set; } = 1;

    /// <summary>滑块每一格的大小；0 表示可以连续取值。整数属性不填时按 1。</summary>
    public double Step { get; set; }

    /// <summary>当前值后面写的单位，例如“米”；不填就不写。</summary>
    public string Unit { get; set; } = "";

    /// <summary>当前值的数字格式，例如“0.0”；不填时整数按“0”，小数按“0.##”。</summary>
    public string Format { get; set; } = "";

    /// <summary>鼠标停在这一项上时显示的说明；不填就没有。</summary>
    public string Tip { get; set; } = "";

    /// <summary>
    /// 另一个 bool 设置项的属性名：它为 false 时，这一项变灰不能改。
    /// 例如“站名从第几级显示”只在“显示站名”打开时才有意义。
    /// </summary>
    public string EnabledBy { get; set; } = "";
}