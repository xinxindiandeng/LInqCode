using System.Globalization;
using LinqCode.Arc.Localization;
using LinqCode.Arc.Services.Mvvm;

namespace LinqCode.Arc.Services.Results;

/// <summary>
/// 结果表格的「页」：本页行、排序、行数文案与翻页命令。
/// </summary>
/// <remarks>
/// 为什么服务层自己分页，而不是把整个 <see cref="GridResult"/> 塞给界面让它虚拟化：
/// <list type="bullet">
/// <item>一次 <c>Dump</c> 可能是十万行，界面拿到全量就等于把内存和布局都赌上；</item>
/// <item>复制/导出必须与「当前看到的那一页」一致，分页点放在界面就会和表格里的行对不上。</item>
/// </list>
/// 排序同样放在这里：只有一份排好的全量行，翻页才不会出现「第 2 页顺序和第 1 页不一致」。
/// </remarks>
public sealed class GridPager : ObservableObject
{
    /// <summary>每页行数。500 是 WPF 版沿用的值：一屏几十行，500 页内滚动仍流畅。</summary>
    public const int DefaultPageSize = 500;

    private GridResult? _source;
    private List<GridRow> _rows = [];
    private IReadOnlyList<GridRow> _pageRows = [];
    private int _pageSize = DefaultPageSize;
    private int _pageIndex;
    private int? _sortColumn;
    private bool _sortDescending;

    public GridPager()
    {
        PreviousPageCommand = new RelayCommand(PreviousPage, () => CanPrevious);
        NextPageCommand = new RelayCommand(NextPage, () => CanNext);
    }

    /// <summary>当前数据源；为空表示还没有表格结果。</summary>
    public GridResult? Source => _source;

    /// <summary>排序后的全量行数（不是 <see cref="GridResult.Rows"/> 的长度，排序不改变数量，但保留一处口径）。</summary>
    public int TotalRows => _rows.Count;

    public int PageSize
    {
        get => _pageSize;
        set
        {
            var size = Math.Max(1, value);
            if (!SetProperty(ref _pageSize, size))
            {
                return;
            }

            _pageIndex = 0;
            RaisePageChanged();
        }
    }

    /// <summary>0 起页号。</summary>
    public int PageIndex => _pageIndex;

    public int PageCount => _rows.Count == 0 ? 1 : ((_rows.Count - 1) / PageSize) + 1;

    /// <summary>本页的行，界面直接绑它。页切片在状态变化时才重算，读取不分配。</summary>
    public IReadOnlyList<GridRow> PageRows => _pageRows;

    private void RefreshPageRows()
    {
        if (_rows.Count == 0 || _pageIndex * PageSize >= _rows.Count)
        {
            _pageRows = [];
            return;
        }

        var start = _pageIndex * PageSize;
        var count = Math.Min(PageSize, _rows.Count - start);
        _pageRows = _rows.GetRange(start, count);
    }

    /// <summary>源结果被行数上限截断：行数文案要把 <c>+</c> 带上，否则表格看起来是完整的。</summary>
    public bool HasMore => _source?.HasMore == true;

    /// <summary>表头右上的行数：本页行数与总数不同时写成 <c>500 / 12000 行</c>。</summary>
    public string RowsText
    {
        get
        {
            var visible = PageRows.Count;
            var total = _rows.Count;
            var hub = ArcLocalizationHub.Current;
            if (hub is null)
            {
                return GridText.RowsText(visible, total, HasMore);
            }

            var suffix = HasMore ? "+" : string.Empty;
            return visible == total
                ? hub.Format("Grid.Rows", visible.ToString(CultureInfo.InvariantCulture) + suffix)
                : hub.Format(
                    "Grid.RowsOfTotal",
                    visible.ToString(CultureInfo.InvariantCulture),
                    total.ToString(CultureInfo.InvariantCulture) + suffix);
        }
    }

    /// <summary>表头右下的页码：<c>第 1-500 / 共 12000 行</c>。</summary>
    public string PageText
    {
        get
        {
            if (_rows.Count == 0)
            {
                return string.Empty;
            }

            var first = (_pageIndex * PageSize) + 1;
            var last = first + PageRows.Count - 1;
            var suffix = HasMore ? "+" : string.Empty;
            var hub = ArcLocalizationHub.Current;
            if (hub is not null)
            {
                return hub.Format(
                    "Grid.PageOfTotal",
                    first.ToString(CultureInfo.InvariantCulture),
                    last.ToString(CultureInfo.InvariantCulture),
                    _rows.Count.ToString(CultureInfo.InvariantCulture) + suffix);
            }

            return string.Create(
                CultureInfo.InvariantCulture,
                $"第 {first}-{last} / 共 {_rows.Count}{suffix} 行");
        }
    }

    public bool CanPrevious => _pageIndex > 0;

    public bool CanNext => _pageIndex + 1 < PageCount;

    public RelayCommand PreviousPageCommand { get; }

    public RelayCommand NextPageCommand { get; }

    /// <summary>当前排序列（0 起）；为空表示保持结果原始顺序。</summary>
    public int? SortColumn => _sortColumn;

    public bool SortDescending => _sortDescending;

    /// <summary>换成另一张表格。页码、排序全部复位——沿用旧页码会落到空页上。</summary>
    public void Load(GridResult? grid)
    {
        _source = grid;
        _rows = grid is null ? [] : [.. grid.Rows];
        _pageIndex = 0;
        _sortColumn = null;
        _sortDescending = false;
        RaisePageChanged();
        RaisePropertyChanged(nameof(Source));
        RaisePropertyChanged(nameof(SortColumn));
        RaisePropertyChanged(nameof(SortDescending));
    }

    /// <summary>
    /// 点表头排序：同列再点切换升降序，换列则按升序重来。
    /// </summary>
    /// <remarks>
    /// 数字列按数值比而不是按字符串比：否则 <c>100</c> 会排在 <c>9</c> 前面，
    /// 而表格里恰好全是字符串（功能层已经格式化过）。
    /// </remarks>
    public void SortBy(int columnIndex)
    {
        if (_source is null || columnIndex < 0 || columnIndex >= _source.Columns.Count)
        {
            return;
        }

        if (_sortColumn == columnIndex)
        {
            _sortDescending = !_sortDescending;
        }
        else
        {
            _sortColumn = columnIndex;
            _sortDescending = false;
        }

        // 每行排序键只解析一次，并先判断整列是否都是有限数值：
        // 旧实现「两边都能 parse 才比数值，否则退字符串」，混合列（9、10、1a）同时有
        // 9<10、10<1a、1a<9 三个关系，比较器不满足传递性，排序结果取决于比较顺序。
        var keyed = new List<(GridRow Row, int Index, string Text, double Number)>(_rows.Count);
        var allNumbers = true;
        var hasNumber = false;
        for (var index = 0; index < _rows.Count; index++)
        {
            var text = GridText.CellText(_rows[index], columnIndex);
            var isNumber = double.TryParse(text, NumberStyles.Any, CultureInfo.InvariantCulture, out var number)
                && double.IsFinite(number);
            if (text.Length > 0)
            {
                if (isNumber)
                {
                    hasNumber = true;
                }
                else
                {
                    allNumbers = false;
                }
            }

            keyed.Add((_rows[index], index, text, isNumber ? number : 0));
        }

        var numericColumn = allNumbers && hasNumber;
        keyed.Sort((left, right) =>
        {
            int result;
            if (numericColumn)
            {
                // 空单元格排最前（与字符串比较一致）；整列同口径，不会出现数值/文本混比。
                var leftEmpty = left.Text.Length == 0;
                var rightEmpty = right.Text.Length == 0;
                result = leftEmpty != rightEmpty
                    ? (leftEmpty ? -1 : 1)
                    : left.Number.CompareTo(right.Number);
            }
            else
            {
                result = string.Compare(left.Text, right.Text, StringComparison.OrdinalIgnoreCase);
            }

            if (_sortDescending)
            {
                result = -result;
            }

            // 稳定排序：相等时按原始位置，翻页时同样的值不会跳来跳去。
            return result != 0 ? result : left.Index.CompareTo(right.Index);
        });

        _rows = [.. keyed.Select(entry => entry.Row)];
        _pageIndex = 0;
        RaisePageChanged();
        RaisePropertyChanged(nameof(SortColumn));
        RaisePropertyChanged(nameof(SortDescending));
    }

    public void PreviousPage()
    {
        if (!CanPrevious)
        {
            return;
        }

        _pageIndex--;
        RaisePageChanged();
    }

    public void NextPage()
    {
        if (!CanNext)
        {
            return;
        }

        _pageIndex++;
        RaisePageChanged();
    }

    /// <summary>
    /// 复制的文本：给了选中行就只复制选中的，没给就是整页。
    /// </summary>
    /// <remarks>
    /// 与服务层的行对象同源（<see cref="GridRow"/>），所以界面不用把选中项换成索引再换回来——
    /// 那种来回换在有排序/分页时正是最容易错位的地方。
    /// </remarks>
    public string ToTsv(IReadOnlyList<GridRow>? rows = null) =>
        _source is null
            ? string.Empty
            : GridText.ToTsv(_source, rows ?? PageRows);

    /// <summary>导出的 CSV 文本（UTF-8 BOM 由界面写盘时决定）。</summary>
    public string ToCsv(IReadOnlyList<GridRow>? rows = null) =>
        _source is null
            ? string.Empty
            : GridText.ToCsv(_source, rows ?? PageRows);

    private void RaisePageChanged()
    {
        RefreshPageRows();
        RaisePropertyChanged(nameof(PageIndex));
        RaisePropertyChanged(nameof(PageCount));
        RaisePropertyChanged(nameof(PageRows));
        RaisePropertyChanged(nameof(RowsText));
        RaisePropertyChanged(nameof(PageText));
        RaisePropertyChanged(nameof(CanPrevious));
        RaisePropertyChanged(nameof(CanNext));
        RaisePropertyChanged(nameof(TotalRows));
        PreviousPageCommand.RaiseCanExecuteChanged();
        NextPageCommand.RaiseCanExecuteChanged();
    }
}
