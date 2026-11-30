using LinqCode.Abstractions.Ai;
using LinqCode.Abstractions.Semantic;
using LinqCode.Arc.Localization;
using LinqCode.Arc.Services.Documents;
using LinqCode.Core.Queries;

namespace LinqCode.Arc.Services.Ai;

/// <summary>当前标签页作为 AI 工作区；文本修改通过界面线程回写并照常标脏。</summary>
public sealed class ArcScriptWorkspace : IScriptWorkspace
{
    private readonly Func<ArcDocument?> _current;
    private readonly Action<Action> _post;

    public ArcScriptWorkspace(Func<ArcDocument?> current, Action<Action>? post = null)
    {
        _current = current ?? throw new ArgumentNullException(nameof(current));
        _post = post ?? (action => action());
    }

    /// <summary>取词：键存在用本地化文本，否则回退（与 <see cref="OutputPanelModel"/> 同一套路）。</summary>
    private static string Loc(string key, string fallback) => ArcLocalizationHub.Current?[key] ?? fallback;

    public DocumentSnapshot? Current =>
        _current() is { } document
            ? new DocumentSnapshot(QueryDocument.Parse(document.Code))
            : null;

    public string? DocumentId
    {
        get
        {
            var document = _current();
            return document is null ? null : DocumentIdOf(document);
        }
    }

    public int Version => _current()?.Revision ?? 0;

    public string ContentHash => AiContentHash.Compute(_current()?.Code ?? string.Empty);

    public event EventHandler? Changed;

    public Task ApplyTextAsync(string text, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(text);
        cancellationToken.ThrowIfCancellationRequested();
        var document = _current() ?? throw new InvalidOperationException(Loc("Ai.NoScript", "没有打开的脚本"));
        var completed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _post(() =>
        {
            try
            {
                document.Code = text;
                Changed?.Invoke(this, EventArgs.Empty);
                completed.SetResult(true);
            }
            catch (Exception exception)
            {
                completed.SetException(exception);
            }
        });
        return completed.Task;
    }

    internal static string DocumentIdOf(ArcDocument document) =>
        document.FilePath ?? $"{document.Title}#{document.GetHashCode():x8}";
}
