using LinqCode.Abstractions.Execution;
using LinqCode.Abstractions.Results;

namespace LinqCode.Arc.Services.Results;

/// <summary>
/// 把功能层写回的块转交给文档对象。
/// </summary>
/// <remarks>
/// 功能层只认 <see cref="IResultSink"/>，这里不做任何格式化——
/// 表格单元格已经是 invariant 字符串，重复格式化只会让两个前端显示不一致。
/// 会话在后台线程写结果，文档自己负责把回写排到界面线程（它持有 <c>post</c>）；
/// 这一层只管转交，不然「谁负责切线程」就成了两处各写一半的暗规则。
/// </remarks>
internal sealed class ArcResultSink(Documents.ArcDocument document) : IResultSink
{
    private readonly Documents.ArcDocument _document = document
        ?? throw new ArgumentNullException(nameof(document));

    public Task WriteAsync(ResultChunk chunk, CancellationToken cancellationToken)
    {
        _document.Accept(chunk);
        return Task.CompletedTask;
    }

    public Task WriteStatusAsync(QueryStatusInfo status, CancellationToken cancellationToken)
    {
        _document.AcceptStatus(status);
        return Task.CompletedTask;
    }
}
