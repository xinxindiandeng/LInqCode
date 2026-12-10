using System.Globalization;
using System.Net;
using System.Text;
using LinqCode.Abstractions.Results;

namespace LINQPad.Controls;

/// <summary>
/// 下拉框 / 列表框（参考实现的 <c>SelectBox</c>）：选中项变化时在脚本线程上跑回调。
/// </summary>
/// <remarks>
/// 【<c>SelectedIndex</c> 与 <c>SelectedIndexes</c> 是同一份状态的两个视图】
/// 参考实现两个都暴露：单选场景用前者（<c>-1</c> 表示没选中），多选场景用后者。
/// 各自持一个字段会让「设了 A 却没影响 B」，所以这里只有一份 <c>_selected</c>。
/// <para>
/// 【选项展示用 <c>ToString()</c>】参考实现的 <c>Options</c> 是 <c>object[]</c>，
/// 允许直接塞进任意对象（常见是匿名对象或实体）。值是索引而不是对象本身 ——
/// 对象没有稳定的跨进程标识，回传索引再映射回 <c>Options[i]</c> 才不会错位。
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var box = new SelectBox(["北京", "上海"], 0, s =&gt; s.SelectedOption.Dump());
/// box.Dump();
/// </code>
/// </example>
public class SelectBox : Control
{
    private int[] _selected = [];
    private object[] _options = [];
    private SelectBoxKind _kind = SelectBoxKind.DropDown;

    /// <summary>用选项、初始选中项与回调构造。</summary>
    /// <param name="options">选项（展示用 <c>ToString()</c>）。</param>
    /// <param name="selectedIndex">初始选中索引；<c>-1</c> 表示不选。</param>
    /// <param name="onSelectionChanged">选中变化回调。</param>
    public SelectBox(object[]? options = null, int selectedIndex = 0, Action<SelectBox>? onSelectionChanged = null)
        : base("select")
    {
        Options = options ?? [];
        SelectedIndex = selectedIndex;
        if (onSelectionChanged is not null)
        {
            SelectionChanged += (_, _) => onSelectionChanged(this);
        }
    }

    /// <summary>用字符串选项构造（参考实现的重载，等价于 <see cref="SelectBox(object[], int, Action{SelectBox})"/>）。</summary>
    /// <param name="options">选项。</param>
    public SelectBox(string[] options)
        : this((object[])(options ?? []), 0, null)
    {
    }

    /// <summary>用形态与字符串选项构造。</summary>
    /// <param name="kind">下拉 / 列表 / 多选列表。</param>
    /// <param name="options">选项。</param>
    public SelectBox(SelectBoxKind kind, string[] options)
        : this(kind, (object[])(options ?? []), 0, null)
    {
    }

    /// <summary>用形态、选项、初始选中项与回调构造。</summary>
    /// <param name="kind">下拉 / 列表 / 多选列表。</param>
    /// <param name="options">选项。</param>
    /// <param name="selectedIndex">初始选中索引。</param>
    /// <param name="onSelectionChanged">选中变化回调。</param>
    public SelectBox(SelectBoxKind kind, object[]? options, int selectedIndex, Action<SelectBox>? onSelectionChanged)
        : this(options, selectedIndex, onSelectionChanged) => Kind = kind;

    /// <summary>选中项变化。</summary>
    public event EventHandler? SelectionChanged;

    /// <summary>选项。</summary>
    public object[] Options
    {
        get => _options;
        set
        {
            _options = value ?? [];
            // 换选项后旧索引可能越界：留着会让「选中第 5 项」指向一个不存在的位置。
            _selected = [.. _selected.Where(index => index >= 0 && index < _options.Length)];
        }
    }

    /// <summary>形态：下拉 / 列表 / 多选列表。</summary>
    public SelectBoxKind Kind
    {
        get => _kind;
        set
        {
            _kind = value;
            if (value == SelectBoxKind.MultiSelectListBox)
            {
                HtmlElement["multiple"] = "multiple";
                return;
            }

            HtmlElement.SetAttribute("multiple", string.Empty);
        }
    }

    /// <summary>列表形态可见的行数；<see langword="null"/> 表示交给浏览器。</summary>
    public int? HeightInRows
    {
        get => int.TryParse(HtmlElement["size"], out var value) ? value : null;
        set
        {
            if (value is { } rows)
            {
                HtmlElement["size"] = rows.ToString(CultureInfo.InvariantCulture);
                return;
            }

            HtmlElement.SetAttribute("size", string.Empty);
        }
    }

    /// <summary>单选索引；<c>-1</c> 表示没选中。多选时取第一个。</summary>
    public int SelectedIndex
    {
        get => _selected.Length > 0 ? _selected[0] : -1;
        set => _selected = value >= 0 && value < _options.Length ? [value] : [];
    }

    /// <summary>多选索引（按升序）。</summary>
    public int[] SelectedIndexes
    {
        get => [.. _selected];
        set => _selected = value is null
            ? []
            : [.. value.Where(index => index >= 0 && index < _options.Length).Distinct().Order()];
    }

    /// <summary>单选时选中的对象；没选中时为 <see langword="null"/>。</summary>
    public object? SelectedOption => SelectedIndex >= 0 ? _options[SelectedIndex] : null;

    /// <summary>多选时选中的对象。</summary>
    public object[] SelectedOptions => [.. _selected.Select(index => _options[index])];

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
    internal override bool HasHandlers => base.HasHandlers || SelectionChanged is not null;

    /// <inheritdoc />
    protected override string? AdditionalCssClass => "lp-select";

    /// <inheritdoc />
    protected override void RenderBody(StringBuilder builder)
    {
        for (var index = 0; index < _options.Length; index++)
        {
            builder.Append("<option value=\"").Append(index.ToString(CultureInfo.InvariantCulture)).Append('"');
            if (_selected.Contains(index))
            {
                // 布尔属性写成名值对：HTML 允许裸写 selected，严格 XML 解析器不接受
                // （「'>' is an unexpected token, expected '='」），而我们产物的消费方里两者都有。
                builder.Append(" selected=\"selected\"");
            }

            builder.Append('>')
                .Append(WebUtility.HtmlEncode(_options[index]?.ToString() ?? string.Empty))
                .Append("</option>");
        }
    }

    /// <inheritdoc />
    internal override void ApplyEvent(ControlEvent controlEvent)
    {
        ArgumentNullException.ThrowIfNull(controlEvent);
        if (controlEvent.Kind != ControlEventKind.Selection)
        {
            base.ApplyEvent(controlEvent);
            return;
        }

        SelectedIndexes = controlEvent.SelectedIndexes ?? [];
        SelectionChanged?.Invoke(this, EventArgs.Empty);
    }
}
