using System.Collections;
using System.Globalization;
using System.Reflection;
using LinqCode.Abstractions.Results;

namespace LinqCode.UI.Grid;

public sealed partial class GridDataSource : IGridSource
{
    // 列推断：匿名类型按属性、字典按键、标量给单列 Value；值读取与简单类型判定配套。
    public static string FormatValue(object? value) => value switch
    {
        null => string.Empty,
        string text => text,
        DateTime time => time.ToString("O", CultureInfo.InvariantCulture),
        DateTimeOffset time => time.ToString("O", CultureInfo.InvariantCulture),
        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString() ?? string.Empty,
    };

    private IReadOnlyList<GridColumn> InferColumnsCore()
    {
        var columns = new List<GridColumn>();
        var names = new HashSet<string>(StringComparer.Ordinal);
        var properties = new Dictionary<string, PropertyInfo>(StringComparer.Ordinal);

        // 非 IList 源只能顺着游标取前缀，不能另开一次 GetEnumerator：
        // 源可能是不可重启的（活 DataReader 包装、one-shot 迭代器），第二次枚举会抛异常或拿到空。
        // 这里让 EnsureCached 复用同一条游标，列推断读的就是缓存的第一项。
        if (_source is not IList)
        {
            EnsureCached(1, CancellationToken.None);
        }

        var candidates = _source is IList listSource ? listSource.Cast<object?>() : _cache.Take(1);
        foreach (var item in candidates)
        {
            if (item is null)
            {
                continue;
            }

            if (item is IDictionary dictionary)
            {
                foreach (var key in dictionary.Keys)
                {
                    var name = Convert.ToString(key, CultureInfo.InvariantCulture) ?? string.Empty;
                    if (names.Add(name))
                    {
                        columns.Add(new GridColumn(name, dictionary[key]?.GetType() ?? typeof(object)));
                    }
                }

                break;
            }

            var type = item.GetType();
            if (IsSimple(type))
            {
                if (names.Add(ValueColumn))
                {
                    columns.Add(new GridColumn(ValueColumn, type));
                }

                break;
            }

            var foundAny = false;
            foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (property.GetIndexParameters().Length > 0)
                {
                    continue;
                }

                foundAny = true;
                properties[property.Name] = property;
                if (!names.Add(property.Name))
                {
                    continue;
                }

                var value = property.GetValue(item);
                columns.Add(new GridColumn(property.Name, value?.GetType() ?? property.PropertyType));
            }

            if (foundAny && columns.Count > 0)
            {
                break;
            }
        }

        _properties = properties;

        if (columns.Count == 0)
        {
            columns.Add(new GridColumn(ValueColumn, typeof(object)));
        }

        return columns;
    }

    private object? GetValue(object? item, string columnName)
    {
        if (item is null)
        {
            return null;
        }

        if (item is IDictionary dictionary)
        {
            return dictionary.Contains(columnName) ? dictionary[columnName] : null;
        }

        if (IsSimple(item.GetType()))
        {
            return item;
        }

        if (_properties is not null && _properties.TryGetValue(columnName, out var property))
        {
            return property.GetValue(item);
        }

        var fallback = item.GetType().GetProperty(columnName, BindingFlags.Public | BindingFlags.Instance);
        return fallback?.GetValue(item);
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
