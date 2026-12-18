using System.ComponentModel;
using LinqCode.Abstractions.Results;

namespace LinqCode.Arc.Services.Results;

/// <summary>
/// 交互控件块：脚本 <c>Dump</c> 出来的 <c>TextBox</c> / <c>Button</c> / <c>CheckBox</c> 等，
/// 在 Arc 里用原生控件还原。
/// </summary>
/// <remarks>
/// 【为什么需要这一块】WPF 版把这些控件交给 WebView2 渲染并在 JS 里接线；Avalonia 没有等价的
/// WebView（引 WebView2 就把跨平台废了）。与其把控件块降级成一行文字，不如自己画控件、
/// 自己把事件送回脚本 —— 事件载荷仍是同一个 <see cref="ControlEvent"/>，脚本侧一行都不用改。
/// <para>
/// 【认领失败为什么把整块标灰】脚本结束后事件没人收（<see cref="Send"/> 返回 false）；
/// 让用户继续点一个永远不会有反应的按钮比标灰更糟。
/// </para>
/// </remarks>
public sealed class ControlResult : DocumentResult, INotifyPropertyChanged
{
    private bool _isDead;

    public ControlResult(string title, IReadOnlyList<ControlNode> nodes)
        : base(title)
    {
        Nodes = nodes;
        foreach (var node in nodes)
        {
            node.Owner = this;
        }
    }

    /// <summary>按文档顺序排好的控件与零散文字。</summary>
    public IReadOnlyList<ControlNode> Nodes { get; }

    /// <summary>把一条事件送回正在运行的脚本；未接线时为 <see langword="null"/>。</summary>
    public Func<ControlEvent, Task<bool>>? Send { get; set; }

    /// <summary>脚本已经结束（事件无人认领）。界面据此禁用整块。</summary>
    public bool IsDead
    {
        get => _isDead;
        set
        {
            if (_isDead == value)
            {
                return;
            }

            _isDead = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsDead)));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>发一条事件；没人认领就把整块标灰。</summary>
    /// <param name="controlEvent">事件载荷。</param>
    public async Task SendAsync(ControlEvent controlEvent)
    {
        var send = Send;
        if (send is null)
        {
            IsDead = true;
            return;
        }

        try
        {
            if (!await send(controlEvent).ConfigureAwait(true))
            {
                IsDead = true;
            }
        }
        catch (Exception ex)
        {
            // 事件通道断掉（会话已释放）与「脚本不认这个控件」对用户是同一件事：控件失效。
            System.Diagnostics.Debug.WriteLine($"控件事件发送失败：{ex}");
            IsDead = true;
        }
    }
}

/// <summary>控件块里的一个元素：控件或一段文字。</summary>
/// <remarks>
/// 用「抽象基类 + 每个形态一个子类」而不是「一个类加 Kind 枚举」：界面靠隐式
/// <c>DataTemplate</c> 按类型挑模板，多一个形态只多一个模板，不必回头改已有的模板。
/// </remarks>
public abstract class ControlNode(string controlId)
{
    /// <summary>渲染时分配的 DOM id（<c>lpctl-N</c>）；纯文字节点为空串。</summary>
    public string ControlId { get; } = controlId;

    /// <summary>事件要发回的那一块（由 <see cref="ControlResult"/> 构造时回填）。</summary>
    internal ControlResult? Owner { get; set; }
}

/// <summary>控件之间的零散文字（<c>new Div(new Control[]{ box, new Span("说明") })</c>）。</summary>
public sealed class TextNode(string text) : ControlNode(string.Empty)
{
    public string Text { get; } = text;
}

/// <summary>超链接。<see cref="Href"/> 为空表示「点一下跑脚本」，非空表示外链。</summary>
public sealed class HyperlinkNode(string controlId, string text, string? href) : ControlNode(controlId)
{
    public string Text { get; } = text;

    public string? Href { get; } = href;
}

/// <summary>按钮。</summary>
public sealed class ButtonNode(string controlId, string text) : ControlNode(controlId)
{
    public string Text { get; } = text;
}

/// <summary>单行 / 密码 / 多行文本框：三种形态只差一个属性，不拆成三个类。</summary>
public sealed class TextBoxNode(string controlId, string text, bool isPassword, bool isMultiline)
    : ControlNode(controlId)
{
    /// <summary>最近一次与脚本同步的文本；界面拿它判断「这次变化是不是初始化」。</summary>
    public string Text { get; set; } = text;

    public bool IsPassword { get; } = isPassword;

    public bool IsMultiline { get; } = isMultiline;

    /// <summary>密码掩码字符；非密码框为 <c>'\0'</c>（Avalonia 按「不掩码」处理）。</summary>
    public char Mask => IsPassword ? '\u25CF' : '\0';
}

/// <summary>复选框。</summary>
public sealed class CheckNode(string controlId, string text, bool isChecked) : ControlNode(controlId)
{
    public string Text { get; } = text;

    public bool IsChecked { get; } = isChecked;
}

/// <summary>单选按钮；<see cref="Group"/> 相同的互斥（对应 HTML 的 <c>name</c>）。</summary>
public sealed class RadioNode(string controlId, string text, bool isChecked, string group)
    : ControlNode(controlId)
{
    public string Text { get; } = text;

    public bool IsChecked { get; } = isChecked;

    public string Group { get; } = group;
}

/// <summary>下拉框。</summary>
public sealed class SelectNode(string controlId, IReadOnlyList<string> options, int selectedIndex)
    : ControlNode(controlId)
{
    public IReadOnlyList<string> Options { get; } = options;

    /// <summary>最近一次与脚本同步的选中项；拿它区分「初始化」与「用户换了一项」。</summary>
    public int SelectedIndex { get; set; } = selectedIndex;
}

/// <summary>多选列表（<c>SelectBoxKind.MultiSelectListBox</c>）。</summary>
public sealed class MultiSelectNode(string controlId, IReadOnlyList<string> options, int[] selectedIndexes)
    : ControlNode(controlId)
{
    public IReadOnlyList<string> Options { get; } = options;

    public int[] SelectedIndexes { get; set; } = selectedIndexes;
}

/// <summary>滑块。</summary>
public sealed class RangeNode(string controlId, int min, int max, int value, int step)
    : ControlNode(controlId)
{
    public int Min { get; } = min;

    public int Max { get; } = max;

    /// <summary>最近一次与脚本同步的数值；拿它区分「初始化」与「用户拖动」。</summary>
    public int Value { get; set; } = value;

    public int Step { get; } = step;
}

/// <summary>文件选择：只回传文件名（与 <c>FilePicker</c> 的语义一致）。</summary>
public sealed class FileNode(string controlId, string initialName) : ControlNode(controlId), INotifyPropertyChanged
{
    private string _fileName = initialName;

    public string FileName
    {
        get => _fileName;
        set
        {
            if (string.Equals(_fileName, value, StringComparison.Ordinal))
            {
                return;
            }

            _fileName = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(FileName)));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}
