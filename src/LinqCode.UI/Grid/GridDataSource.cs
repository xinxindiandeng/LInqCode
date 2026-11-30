using System.Collections;
using System.Globalization;
using System.Reflection;
using LinqCode.Abstractions.Results;

namespace LinqCode.UI.Grid;

public sealed record GridColumn(string Name, Type Type);

public sealed record GridDataPage(IReadOnlyList<object?> Items, int Offset, int? TotalCount);

/// <summary>结果网格数据源：只枚举当前页，自动推断列并按列对齐复制。</summary>
public sealed partial class GridDataSource : IGridSource
{
    private const string ValueColumn = "Value";
    private readonly IEnumerable _source;
    private readonly System.Threading.Lock _gate = new();

    // 非 IList 源只能顺序枚举：保留已读前缀和游标，翻页不再从 0 重扫（旧实现总计 O(n²)）。
    private readonly List<object?> _cache = [];
    private IEnumerator? _enumerator;
    private bool _exhausted;

    private IReadOnlyList<GridColumn>? _columns;
    private IReadOnlyDictionary<string, PropertyInfo>? _properties;

    public GridDataSource(IEnumerable source)
    {
        ArgumentNullException.ThrowIfNull(source);
        _source = source;
    }

    public IReadOnlyList<GridColumn> Columns
    {
        get
        {
            var columns = _columns;
            if (columns is null)
            {
                lock (_gate)
                {
                    columns = _columns ??= InferColumnsCore();
                }
            }

            return columns;
        }
    }

    public IReadOnlyList<GridColumn> InferColumns() => Columns;
}
