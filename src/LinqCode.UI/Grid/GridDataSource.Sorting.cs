using System.Collections;
using System.Globalization;
using LinqCode.Abstractions.Results;

namespace LinqCode.UI.Grid;

public sealed partial class GridDataSource : IGridSource
{
    /// <summary>只有可随机访问的列表源才能整表排序：流式源排全量会把未知长度的迭代器一次读完。</summary>
    public bool CanSort => _source is IList;

    /// <summary>
    /// 按某一列排序全量行，返回排好的新列表；源不支持整表排序或列号无效时返回 <c>null</c>。
    /// </summary>
    /// <remarks>
    /// 口径与 Arc 端 <c>GridPager</c> 一致：整列都为有限数值时按数值比（空单元格排最前），
    /// 否则整列按不区分大小写的文本比；相等时保留原始顺序，翻页时顺序稳定。
    /// 显示上空值写作 <c>null</c>，排序键也用它，和屏幕上看到的一致。
    /// </remarks>
    public IReadOnlyList<object?>? SortBy(int columnIndex, bool descending)
    {
        if (_source is not IList list)
        {
            return null;
        }

        var columns = Columns;
        if (columnIndex < 0 || columnIndex >= columns.Count)
        {
            return null;
        }

        var columnName = columns[columnIndex].Name;
        var keyed = new List<(object? Item, int Index, string Text, double Number)>(list.Count);
        var allNumbers = true;
        var hasNumber = false;
        for (var index = 0; index < list.Count; index++)
        {
            var item = list[index];
            var value = GetValue(item, columnName);
            var text = value is null ? "null" : FormatValue(value);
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

            keyed.Add((item, index, text, isNumber ? number : 0));
        }

        var numericColumn = allNumbers && hasNumber;
        keyed.Sort((left, right) =>
        {
            int result;
            if (numericColumn)
            {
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

            if (descending)
            {
                result = -result;
            }

            return result != 0 ? result : left.Index.CompareTo(right.Index);
        });

        return [.. keyed.Select(entry => entry.Item)];
    }
}
