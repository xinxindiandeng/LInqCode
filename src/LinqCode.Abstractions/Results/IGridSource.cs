namespace LinqCode.Abstractions.Results;

public sealed record GridPage(IReadOnlyList<IReadOnlyList<string?>> Rows, int TotalRows, int Offset);

/// <summary>网格分页契约。M2 结果管线预留，M3 数据网格实现。</summary>
public interface IGridSource
{
    Task<GridPage> GetPageAsync(int offset, int count, CancellationToken cancellationToken);
}
