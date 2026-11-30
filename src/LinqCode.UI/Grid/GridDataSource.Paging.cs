using System.Collections;
using System.Globalization;
using System.Reflection;
using LinqCode.Abstractions.Results;

namespace LinqCode.UI.Grid;

public sealed partial class GridDataSource : IGridSource
{
    // 分页：按需把源枚举往后拉，缓存与游标由 _cache/_enumerator 共同维护。三段落一处就会重复枚举。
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
}
