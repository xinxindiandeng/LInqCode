using LinqCode.Arc.Services.Mvvm;

namespace LinqCode.Arc.Dialogs;

public enum TableRowState
{
    Unchanged,
    Added,
    Modified,
}

/// <summary>数据编辑行：按列序号读写，保存时由窗口按状态批量提交。</summary>
public sealed class TableRowModel : ObservableObject
{
    private readonly object?[] _values;
    private readonly object?[] _original;
    private TableRowState _state;

    public TableRowModel(IReadOnlyList<object?> values, object? key, TableRowState state = TableRowState.Unchanged)
    {
        _values = values.ToArray();
        _original = values.ToArray();
        Key = key;
        _state = state;
    }

    public object? Key { get; private set; }

    public object? OriginalAt(int index) => _original[index];

    /// <summary>部分保存失败后，已落库的行要收敛为干净状态，重试时才不会再次提交。</summary>
    public void AcceptChanges(object? newKey = null)
    {
        if (newKey is not null)
        {
            Key = newKey;
        }

        Array.Copy(_values, _original, _values.Length);
        State = TableRowState.Unchanged;
    }

    public TableRowState State
    {
        get => _state;
        set => SetProperty(ref _state, value);
    }

    public int Count => _values.Length;

    /// <summary>DataGrid 通过索引器绑定单元格；下标变化只影响显示，不改行状态。</summary>
    public object? this[int index]
    {
        get => _values[index];
        set
        {
            if (Equals(_values[index], value))
            {
                return;
            }

            _values[index] = value;
            RaisePropertyChanged("Item[]");
            if (_state == TableRowState.Unchanged)
            {
                State = TableRowState.Modified;
            }
        }
    }

    public object?[] Snapshot() => _values.ToArray();
}