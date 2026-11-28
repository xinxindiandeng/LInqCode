using LinqCode.UI.Mvvm;

namespace LinqCode.UI.Dialogs;

/// <summary>建表对话框里一行草稿列。</summary>
public sealed class TableColumnDraft : ObservableObject
{
    private string _name;
    private string _dataType;
    private bool _isNullable = true;
    private bool _isPrimaryKey;
    private bool _isAutoIncrement;

    public TableColumnDraft(string name, string dataType = "TEXT")
    {
        _name = name;
        _dataType = dataType;
    }

    public string Name
    {
        get => _name;
        set => SetProperty(ref _name, value);
    }

    public string DataType
    {
        get => _dataType;
        set => SetProperty(ref _dataType, value);
    }

    public bool IsNullable
    {
        get => _isNullable;
        set => SetProperty(ref _isNullable, value);
    }

    public bool IsPrimaryKey
    {
        get => _isPrimaryKey;
        set => SetProperty(ref _isPrimaryKey, value);
    }

    public bool IsAutoIncrement
    {
        get => _isAutoIncrement;
        set => SetProperty(ref _isAutoIncrement, value);
    }
}