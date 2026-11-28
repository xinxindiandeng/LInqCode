using System.Collections.ObjectModel;
using LinqCode.Abstractions.Debugging;
using LinqCode.UI.Mvvm;

namespace LinqCode.UI.Debugging;

/// <summary>局部变量树节点；引用非零的节点在展开时按需拉取子项。</summary>
public sealed class DebugVariableNode : ObservableObject
{
    private readonly Func<int, Task<IReadOnlyList<DebugVariable>>> _loader;
    private readonly string _path;
    private readonly IDictionary<string, string>? _valueTracker;
    private bool _isExpanded;
    private bool _loading;

    public DebugVariableNode(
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

        // 与上一次停点比较：值有变化的节点高亮，便于观察运行过程中的改动。
        if (valueTracker is not null && value.Length > 0)
        {
            ValueChanged = valueTracker.TryGetValue(path, out var previous)
                && !string.Equals(previous, value, StringComparison.Ordinal);
            valueTracker[path] = value;
        }
    }

    public string Name { get; }

    public string Value { get; }

    public string? Type { get; }

    public int VariablesReference { get; }

    /// <summary>相对上一次停点该变量的值是否发生变化。</summary>
    public bool ValueChanged { get; }

    public ObservableCollection<DebugVariableNode> Children { get; } = new();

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

    public static DebugVariableNode CreateScope(
        DebugScope scope,
        Func<int, Task<IReadOnlyList<DebugVariable>>> loader,
        IDictionary<string, string>? valueTracker = null) =>
        new(scope.Name, string.Empty, null, scope.VariablesReference, loader, scope.Name, valueTracker);

    public async Task LoadChildrenAsync()
    {
        if (!HasChildren || _loading || Children.Count > 0)
        {
            return;
        }

        _loading = true;
        try
        {
            var variables = await _loader(VariablesReference).ConfigureAwait(true);
            foreach (var variable in variables)
            {
                Children.Add(new DebugVariableNode(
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
            Children.Add(new DebugVariableNode("<error>", ex.Message, null, 0, _loader));
        }
        finally
        {
            _loading = false;
        }
    }
}
