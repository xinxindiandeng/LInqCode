using LinqCode.Abstractions.Ai;
using LinqCode.Arc.Services.Documents;

namespace LinqCode.Arc.Services.Ai;

/// <summary>把标签、连接与上次运行摘要收成 AI 的轻量上下文。</summary>
public sealed class ArcAiContextProvider : IAiContextProvider
{
    private readonly Func<ArcDocument?> _current;

    public ArcAiContextProvider(Func<ArcDocument?> current)
    {
        _current = current ?? throw new ArgumentNullException(nameof(current));
    }

    public Task<AiContextSnapshot> GetSnapshotAsync(
        bool includeSelection,
        bool includeLastRun,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var document = _current();
        if (document is null)
        {
            return Task.FromResult(new AiContextSnapshot(null, 0, null, null, null));
        }

        var lastRun = includeLastRun && document.HasResults
            ? $"{document.StatusText}；{document.ResultCountText}；{document.ElapsedText}".Trim('；', ' ')
            : null;
        return Task.FromResult(new AiContextSnapshot(
            ArcScriptWorkspace.DocumentIdOf(document),
            document.Revision,
            null,
            document.Connection?.Name,
            lastRun,
            document.Title));
    }
}
