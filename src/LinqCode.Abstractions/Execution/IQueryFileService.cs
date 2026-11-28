using LinqCode.Core.Queries;

namespace LinqCode.Abstractions.Execution;

public sealed record QueryFileContent(string Path, QueryDocument Document);

/// <summary>查询文件读写：保留编码/BOM/换行，解析头部。</summary>
public interface IQueryFileService
{
    QueryFileContent Open(string path);

    void Save(string path, QueryDocument document);

    IReadOnlyList<string> LoadRecentFiles();

    void AddRecentFile(string path);
}
