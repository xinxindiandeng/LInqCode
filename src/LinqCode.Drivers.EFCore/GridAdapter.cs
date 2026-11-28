using System.Collections;

namespace LinqCode.Drivers.EFCore;

public sealed record GridPage(
    IReadOnlyList<object?> Rows,
    int Offset,
    int RequestedCount,
    int? TotalCount);

/// <summary>结果网格分页：只枚举当前页，避免百万行全量物化。</summary>
public static class GridAdapter
{
    public static GridPage ToPage(IEnumerable source, int offset, int count)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        ArgumentOutOfRangeException.ThrowIfNegative(count);

        var total = source is ICollection collection ? collection.Count : (int?)null;
        var start = offset;

        var rows = new List<object?>(Math.Min(count, 256));
        if (count > 0)
        {
            foreach (var item in source)
            {
                if (offset > 0)
                {
                    offset--;
                    continue;
                }

                rows.Add(item);
                if (rows.Count >= count)
                {
                    break;
                }
            }
        }

        return new GridPage(rows, start, count, total);
    }
}
