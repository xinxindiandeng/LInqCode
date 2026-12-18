using System.Collections.ObjectModel;
using LinqCode.Abstractions.Debugging;
using LinqCode.Arc.Localization;
using LinqCode.Arc.Services.Mvvm;

namespace LinqCode.Arc.Services.Debugging;

/// <summary>调用栈里的一帧。序号 0 是当前帧，与 dnspy / WPF 调试面板一致。</summary>
public sealed class ArcDebugFrame
{
    public ArcDebugFrame(DebugStackFrame frame, int index)
    {
        Id = frame.Id;
        Name = frame.Name;
        FilePath = frame.FilePath;
        Line = frame.Line;
        Index = index;
    }

    public int Id { get; }

    public string Name { get; }

    public string? FilePath { get; }

    public int Line { get; }

    public int Index { get; }

    public int Number => Index + 1;

    /// <summary>位置列：没有源码的宿主帧显示 [外部代码]。</summary>
    public string Location => Line > 0
        ? $"{Path.GetFileName(FilePath)}:{Line}"
        : string.IsNullOrEmpty(FilePath) ? ArcLocalizationHub.Current?["Debug.ExternalCode"] ?? "[外部代码]" : string.Empty;

    public override string ToString() => Line > 0 ? $"{Name}  :{Line}" : Name;
}

/// <summary>调试面板的断点行：实心/空心区分适配器是否验证通过，禁用断点用半透明呈现。</summary>
public sealed class ArcBreakpointItem
{
    public ArcBreakpointItem(int line, bool verified, string? message, bool enabled = true)
    {
        Line = line;
        Verified = verified;
        Message = message;
        Enabled = enabled;
    }

    public int Line { get; }

    public bool Verified { get; }

    public string? Message { get; }

    /// <summary>被「禁用全部断点」挂起的行为 false：仍列出来，但不下发给调试器。</summary>
    public bool Enabled { get; }

    public bool IsDisabled => !Enabled;

    public string Display => !Enabled ? $"⊘ {Line}" : Verified ? $"● {Line}" : $"○ {Line}";

    public string? ToolTip => Message;
}

/// <summary>调试面板里的一行源码；当前执行行高亮。</summary>
public sealed class ArcSourceLine : ObservableObject
{
    private bool _isCurrent;

    public ArcSourceLine(int number, string text)
    {
        Number = number;
        Text = text;
    }

    public int Number { get; }

    public string Text { get; }

    public bool IsCurrent
    {
        get => _isCurrent;
        set => SetProperty(ref _isCurrent, value);
    }
}

/// <summary>
/// 适配器输出的一行。拆行的目的只有两个：错误行单独染色，以及让列表控件做虚拟化——
/// 输出可能涨到十几万字符，整段塞进一个 TextBlock 会让测量开销跟着涨。
/// </summary>
public sealed class DebugOutputLine
{
    public DebugOutputLine(string text, bool isError)
    {
        Text = text;
        IsError = isError;
    }

    /// <summary>行文本；不含行尾换行符。</summary>
    public string Text { get; }

    /// <summary>
    /// 是否按「错误」渲染。判定靠关键词：程序自己打印含这些词的行也会被染红——
    /// 输出面板宁可多提示一次，也不放过一个真正的失败。
    /// </summary>
    public bool IsError { get; }
}

/// <summary>局部变量树节点；引用非零的节点在展开时按需拉取子项。</summary>
public sealed class ArcDebugVariableNode : ObservableObject
{
    private readonly Func<int, Task<IReadOnlyList<DebugVariable>>> _loader;
    private readonly string _path;
    private readonly IDictionary<string, string>? _valueTracker;
    private bool _isExpanded;
    private bool _loading;
    private bool _loaded;
    private ArcDebugVariableNode? _placeholder;

    public ArcDebugVariableNode(
        string name,
        string value,
        string? type,
        int variablesReference,
        Func<int, Task<IReadOnlyList<DebugVariable>>> loader,
        string path = "",
        IDictionary<string, string>? valueTracker = null)
    {
        Name = name;
        Value = value;
        Type = type;
        VariablesReference = variablesReference;
        _loader = loader;
        _path = path;
        _valueTracker = valueTracker;

        // 与上一次停点比较：值变化的节点高亮，便于观察运行过程中的改写。
        if (valueTracker is not null && value.Length > 0)
        {
            ValueChanged = valueTracker.TryGetValue(path, out var previous)
                && !string.Equals(previous, value, StringComparison.Ordinal);
            valueTracker[path] = value;
        }

        if (HasChildren)
        {
            // 树控件靠「有子项」才显示展开箭头；真实子项要等展开后再拉，
            // 先放一个占位子项，展开时再换成变量列表。
            _placeholder = new ArcDebugVariableNode(
                ArcLocalizationHub.Current?["Debug.ExpandToLoad"] ?? "（展开以加载…）", string.Empty, null, 0, loader);
            Children.Add(_placeholder);
        }
    }

    public string Name { get; }

    public string Value { get; }

    public string? Type { get; }

    public int VariablesReference { get; }

    public bool ValueChanged { get; }

    public ObservableCollection<ArcDebugVariableNode> Children { get; } = new();

    public bool HasChildren => VariablesReference > 0;

    public bool HasValue => !string.IsNullOrEmpty(Value);

    public bool IsExpanded
    {
        get => _isExpanded;
        set
        {
            if (SetProperty(ref _isExpanded, value))
            {
                _ = LoadChildrenAsync();
            }
        }
    }

    public static ArcDebugVariableNode CreateScope(
        DebugScope scope,
        Func<int, Task<IReadOnlyList<DebugVariable>>> loader,
        IDictionary<string, string>? valueTracker = null) =>
        new(scope.Name, string.Empty, null, scope.VariablesReference, loader, scope.Name, valueTracker);

    public async Task LoadChildrenAsync()
    {
        if (!HasChildren || _loading || _loaded)
        {
            return;
        }

        _loading = true;
        try
        {
            var variables = await _loader(VariablesReference).ConfigureAwait(true);
            if (_placeholder is not null)
            {
                Children.Remove(_placeholder);
                _placeholder = null;
            }

            foreach (var variable in variables)
            {
                Children.Add(new ArcDebugVariableNode(
                    variable.Name,
                    variable.Value,
                    variable.Type,
                    variable.VariablesReference,
                    _loader,
                    string.IsNullOrEmpty(_path) ? variable.Name : $"{_path}.{variable.Name}",
                    _valueTracker));
            }
        }
        catch (DebugSessionException ex)
        {
            Children.Add(new ArcDebugVariableNode("<error>", ex.Message, null, 0, _loader));
        }
        finally
        {
            _loaded = true;
            _loading = false;
        }
    }
}
/// <summary>
/// 监视窗口的一行：表达式 + 最近一次求值结果。
/// <para>
/// 表达式是这一行的身份（去重、删除都按它比对），因此不可变；每次暂停只刷新值与错误标记。
/// </para>
/// <para>
/// 错误与正常值用 <see cref="IsError"/> 区分颜色，<see cref="Value"/> 始终是纯文本，便于复制。
/// </para>
/// </summary>
public sealed class ArcDebugWatchItem : ObservableObject
{
    private string _value = "—";
    private string? _type;
    private bool _isError;

    public ArcDebugWatchItem(string expression)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(expression);
        Expression = expression.Trim();
    }

    public string Expression { get; }

    /// <summary>最近一次求值结果；不在暂停点时为占位符「—」。</summary>
    public string Value
    {
        get => _value;
        private set => SetProperty(ref _value, value);
    }

    /// <summary>适配器给的类型名；求值失败或返回 void 时为空。</summary>
    public string? Type
    {
        get => _type;
        private set
        {
            if (SetProperty(ref _type, value))
            {
                RaisePropertyChanged(nameof(HasType));
            }
        }
    }

    public bool HasType => !string.IsNullOrEmpty(Type);

    public bool IsError
    {
        get => _isError;
        private set => SetProperty(ref _isError, value);
    }

    /// <summary>用一次求值结果刷新本行；<c>null</c> 表示会话已离开暂停点，回到占位符。</summary>
    public void Apply(DebugEvaluation? evaluation)
    {
        if (evaluation is null)
        {
            Value = "—";
            Type = null;
            IsError = false;
            return;
        }

        Value = evaluation.Value;
        Type = evaluation.IsError ? null : evaluation.Type;
        IsError = evaluation.IsError;
    }
}
