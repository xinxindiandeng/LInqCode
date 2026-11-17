using System.Collections;
using System.Globalization;
using System.Reflection;
using Lp.Abstractions.Results;

namespace Lp.UI.Grid;

public sealed record GridColumn(string Name, Type Type);

public sealed record GridDataPage(IReadOnlyList<object?> Items, int Offset, int? TotalCount);

/// <summary>结果网格数据源：只枚举当前页，自动推断列并按列对齐复制。</summary>
public sealed class GridDataSource : IGridSource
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

    public Task<GridDataPage> LoadPageAsync(int offset, int count, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        cancellationToken.ThrowIfCancellationRequested();

        var total = _source is ICollection collection ? collection.Count : (int?)null;
        var items = new List<object?>(Math.Min(count, 256));

        if (_source is IList list)
        {
            var end = Math.Min(list.Count, offset + count);
            for (var index = offset; index < end; index++)
            {
                if ((index & 0x3FF) == 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                }

                items.Add(list[index]);
            }
        }
        else
        {
            lock (_gate)
            {
                var required = offset > int.MaxValue - count ? int.MaxValue : offset + count;
                EnsureCached(required, cancellationToken);

                var end = Math.Min(_cache.Count, required);
                for (var index = offset; index < end; index++)
                {
                    items.Add(_cache[index]);
                }

                // 枚举到底时前缀长度就是总数，翻页条可以不再显示“还有更多”。
                if (_exhausted)
                {
                    total = _cache.Count;
                }
            }
        }

        return Task.FromResult(new GridDataPage(items, offset, total));
    }

    /// <summary>把顺序枚举的结果缓存到至少 <paramref name="required"/> 项；仅在持有 _gate 时调用。</summary>
    private void EnsureCached(int required, CancellationToken cancellationToken)
    {
        if (_exhausted)
        {
            return;
        }

        var enumerator = _enumerator ??= _source.GetEnumerator();
        var scanned = 0;
        while (_cache.Count < required && !_exhausted)
        {
            if ((++scanned & 0x3FF) == 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }

            if (enumerator.MoveNext())
            {
                _cache.Add(enumerator.Current);
                continue;
            }

            _exhausted = true;
            (enumerator as IDisposable)?.Dispose();
            _enumerator = null;
        }
    }

    /// <summary>生成制表符分隔文本。单元格内的换行/制表符替换为空格，保证列对齐。</summary>
    public string CopyRows(IEnumerable<object?> rows, bool includeHeaders = true)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var columns = Columns;
        var builder = new System.Text.StringBuilder();

        if (includeHeaders)
        {
            for (var index = 0; index < columns.Count; index++)
            {
                if (index > 0)
                {
                    builder.Append('\t');
                }

                AppendSanitized(builder, columns[index].Name);
            }

            builder.AppendLine();
        }

        foreach (var item in rows)
        {
            for (var index = 0; index < columns.Count; index++)
            {
                if (index > 0)
                {
                    builder.Append('\t');
                }

                AppendSanitized(builder, FormatValue(GetValue(item, columns[index].Name)));
            }

            builder.AppendLine();
        }

        return builder.ToString();
    }

    /// <summary>生成 RFC 4180 CSV；值与日期保持 InvariantCulture，避免区域设置影响导出。</summary>
    public string ToCsv(IEnumerable<object?> rows, bool includeHeaders = true)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var columns = Columns;
        var builder = new System.Text.StringBuilder();

        if (includeHeaders)
        {
            for (var index = 0; index < columns.Count; index++)
            {
                if (index > 0)
                {
                    builder.Append(',');
                }

                AppendCsvField(builder, columns[index].Name);
            }

            builder.AppendLine();
        }

        foreach (var item in rows)
        {
            for (var index = 0; index < columns.Count; index++)
            {
                if (index > 0)
                {
                    builder.Append(',');
                }

                AppendCsvField(builder, FormatValue(GetValue(item, columns[index].Name)));
            }

            builder.AppendLine();
        }

        return builder.ToString();
    }

    private static void AppendCsvField(System.Text.StringBuilder builder, string value)
    {
        if (value.AsSpan().IndexOfAny(",\"\r\n") < 0)
        {
            builder.Append(value);
            return;
        }

        builder.Append('"');
        foreach (var ch in value)
        {
            if (ch == '"')
            {
                builder.Append('"');
            }

            builder.Append(ch);
        }

        builder.Append('"');
    }

    public async Task<string> CopyRangeAsync(
        int offset,
        int count,
        bool includeHeaders = true,
        CancellationToken cancellationToken = default)
    {
        var page = await LoadPageAsync(offset, count, cancellationToken).ConfigureAwait(false);
        return CopyRows(page.Items, includeHeaders);
    }

    public static string FormatValue(object? value) => value switch
    {
        null => string.Empty,
        string text => text,
        DateTime time => time.ToString("O", CultureInfo.InvariantCulture),
        DateTimeOffset time => time.ToString("O", CultureInfo.InvariantCulture),
        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString() ?? string.Empty,
    };

    async Task<GridPage> IGridSource.GetPageAsync(int offset, int count, CancellationToken cancellationToken)
    {
        var page = await LoadPageAsync(offset, count, cancellationToken).ConfigureAwait(false);
        var columns = Columns;
        var rows = page.Items
            .Select(item => (IReadOnlyList<string?>)columns
                .Select(column => FormatValue(GetValue(item, column.Name)))
                .ToArray())
            .ToArray();

        return new GridPage(rows, page.TotalCount ?? rows.Length, page.Offset);
    }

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

    private static void AppendSanitized(System.Text.StringBuilder builder, string value)
    {
        if (value.AsSpan().IndexOfAny('\t', '\r', '\n') < 0)
        {
            builder.Append(value);
            return;
        }

        foreach (var ch in value)
        {
            builder.Append(ch is '\t' or '\r' or '\n' ? ' ' : ch);
        }
    }
}
