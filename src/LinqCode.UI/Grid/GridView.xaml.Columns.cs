using System.Collections;
using System.Data;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using LinqCode.UI.Localization;

namespace LinqCode.UI.Grid;

public partial class GridView : UserControl
{
    // 列与数据：按列定义建 DataTable、逐单元格取值。属性缓存与按列名取值必须同片。
    private void BuildColumns(IReadOnlyList<GridColumn> columns, int rowCount)
    {
        DataGrid.Columns.Clear();
        var width = rowCount <= 200 ? DataGridLength.Auto : new DataGridLength(140);
        for (var index = 0; index < columns.Count; index++)
        {
            DataGrid.Columns.Add(new DataGridTextColumn
            {
                Header = columns[index].Name,
                Binding = new Binding($"[{index}]"),
                Width = width,
                MinWidth = 56,
                MaxWidth = 520,
                CanUserSort = DataSource?.CanSort ?? false,
            });
        }
    }

    private DataTable BuildTable(IReadOnlyList<GridColumn> columns, IReadOnlyList<object?> items)
    {
        var table = new DataTable { Locale = CultureInfo.CurrentCulture };
        for (var index = 0; index < columns.Count; index++)
        {
            table.Columns.Add("c" + index.ToString(CultureInfo.InvariantCulture), typeof(object));
        }

        foreach (var item in items)
        {
            var cells = new object?[columns.Count];
            for (var index = 0; index < columns.Count; index++)
            {
                // 空值按 Arc 端（GridCell.Text）与 LINQPad 的习惯显示成 null：
                // 导出口走 GridDataSource 拿原始值，不受这里影响，CSV 里仍是空单元格。
                cells[index] = item is null ? "null" : ReadCell(item, columns[index].Name) ?? "null";
            }

            table.Rows.Add(cells);
        }

        return table;
    }

    private object? ReadCell(object item, string columnName)
    {
        if (item is IDictionary dictionary)
        {
            return dictionary.Contains(columnName) ? dictionary[columnName] : null;
        }

        var type = item.GetType();
        if (IsSimple(type))
        {
            return item;
        }

        // 单元格级反射查找缓存在实例上：换数据源即失效，避免旧程序集的类型被长期持有。
        var key = (type, columnName);
        if (!_propertyCache.TryGetValue(key, out var property))
        {
            property = type.GetProperty(columnName, BindingFlags.Public | BindingFlags.Instance);
            if (property is null)
            {
                return null;
            }

            _propertyCache[key] = property;
        }

        return property.GetValue(item);
    }

    private static bool IsSimple(Type type) =>
        type.IsPrimitive
        || type.IsEnum
        || type == typeof(string)
        || type == typeof(decimal)
        || type == typeof(DateTime)
        || type == typeof(DateTimeOffset)
        || type == typeof(TimeSpan)
        || type == typeof(Guid);
}
