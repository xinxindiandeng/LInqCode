using System.Globalization;
using LinqCode.Abstractions.Results;

namespace LINQPad.Controls;

/// <summary>
/// 滑块（参考实现的 <c>RangeControl</c>）：拖动时在脚本线程上跑回调。
/// </summary>
/// <remarks>
/// 【参考实现的 <c>ValueInput</c> 是逐像素触发的】拖动一次会回传很多条消息。
/// 这与 <c>TextBox.TextInput</c> 是同一套语义（实时），做「拖动即预览」的脚本依赖它。
/// <para>
/// 【数值钳制在脚本侧做】浏览器的 <c>min</c> / <c>max</c> 只约束用户拖动的范围，
/// 脚本自己设一个越界的 <see cref="Value"/> 会原样渲染出去。这里在 setter 里夹一次，
/// 让「设了 999 却拖不出 999」这种不一致不可能出现。
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var slider = new RangeControl(0, 100, 50);
/// slider.ValueInput += (_, _) =&gt; slider.Value.Dump();
/// slider.Dump();
/// </code>
/// </example>
public class RangeControl : Control
{
    private int _min;
    private int _max = 100;
    private int _value;

    /// <summary>用范围与初始值构造。</summary>
    /// <param name="min">最小值。</param>
    /// <param name="max">最大值。</param>
    /// <param name="value">初始值。</param>
    public RangeControl(int min = 0, int max = 100, int value = 0)
        : base("input")
    {
        HtmlElement["type"] = "range";
        Min = min;
        Max = max;
        Value = value;
        Step = 1;
    }

    /// <summary>数值变化（拖动中持续触发）。</summary>
    public event EventHandler? ValueInput;

    /// <summary>最小值。</summary>
    public int Min
    {
        get => _min;
        set
        {
            _min = value;
            HtmlElement["min"] = value.ToString(CultureInfo.InvariantCulture);
            _value = Math.Clamp(_value, _min, _max);
        }
    }

    /// <summary>最大值。</summary>
    public int Max
    {
        get => _max;
        set
        {
            _max = value;
            HtmlElement["max"] = value.ToString(CultureInfo.InvariantCulture);
            _value = Math.Clamp(_value, _min, _max);
        }
    }

    /// <summary>当前值（自动夹在 <see cref="Min"/> 与 <see cref="Max"/> 之间）。</summary>
    public int Value
    {
        get => _value;
        set
        {
            _value = Math.Clamp(value, _min, _max);
            HtmlElement["value"] = _value.ToString(CultureInfo.InvariantCulture);
        }
    }

    /// <summary>步长。</summary>
    public int Step
    {
        get => int.TryParse(HtmlElement["step"], out var step) ? step : 1;
        set => HtmlElement["step"] = Math.Max(value, 1).ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>CSS 宽度。</summary>
    public string? Width
    {
        get => Styles["width"];
        set
        {
            if (string.IsNullOrEmpty(value))
            {
                Styles.Remove("width");
                return;
            }

            Styles["width"] = value;
        }
    }

    /// <inheritdoc />
    internal override bool IsInteractive => true;

    /// <inheritdoc />
    internal override bool HasHandlers => base.HasHandlers || ValueInput is not null;

    /// <inheritdoc />
    protected override string? AdditionalCssClass => "lp-range";

    /// <inheritdoc />
    internal override void ApplyEvent(ControlEvent controlEvent)
    {
        ArgumentNullException.ThrowIfNull(controlEvent);
        if (controlEvent.Kind != ControlEventKind.Range)
        {
            base.ApplyEvent(controlEvent);
            return;
        }

        Value = controlEvent.Numeric ?? Value;
        ValueInput?.Invoke(this, EventArgs.Empty);
    }
}
