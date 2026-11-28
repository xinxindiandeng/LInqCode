using LinqCode.Arc.Services.Mvvm;

namespace LinqCode.Arc.Dialogs;

/// <summary>建表草稿：一列一行，类型限定在 SQLite 的四个亲和类型内。</summary>
public sealed class TableColumnDraft : ObservableObject
{
    private static readonly IReadOnlyList<string> SupportedTypes = ["INTEGER", "TEXT", "REAL", "BLOB"];

    private string _name = string.Empty;
    private string _dataType = "TEXT";
    private bool _isNullable = true;
    private bool _isPrimaryKey;
    private bool _isAutoIncrement;

    public string Name
    {
        get => _name;
        set => SetProperty(ref _name, value);
    }

    public IReadOnlyList<string> TypeOptions => SupportedTypes;

    public string DataType
    {
        get => _dataType;
        set
        {
            if (!SetProperty(ref _dataType, value))
            {
                return;
            }

            RaisePropertyChanged(nameof(IsAutoIncrementAllowed));
            if (!IsAutoIncrementAllowed)
            {
                IsAutoIncrement = false;
            }
        }
    }

    public bool IsNullable
    {
        get => _isNullable;
        set => SetProperty(ref _isNullable, value);
    }

    public bool IsPrimaryKey
    {
        get => _isPrimaryKey;
        set
        {
            if (!SetProperty(ref _isPrimaryKey, value))
            {
                return;
            }

            RaisePropertyChanged(nameof(IsAutoIncrementAllowed));
            if (!IsAutoIncrementAllowed)
            {
                IsAutoIncrement = false;
            }
        }
    }

    public bool IsAutoIncrement
    {
        get => _isAutoIncrement;
        set => SetProperty(ref _isAutoIncrement, value);
    }

    /// <summary>SQLite 只有 INTEGER PRIMARY KEY 才能 AUTOINCREMENT。</summary>
    public bool IsAutoIncrementAllowed =>
        IsPrimaryKey && string.Equals(DataType, "INTEGER", StringComparison.OrdinalIgnoreCase);
}