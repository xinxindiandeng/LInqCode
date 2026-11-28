using LinqCode.Abstractions.Ai;

namespace LinqCode.UI.Dialogs;

/// <summary>侧栏用的会话投影：只保留列表需要展示与排序的字段。</summary>
/// <param name="IsCurrent">是否是当前活动会话；列表高亮靠它，不靠 UI 选中态（避免刷新时抖动）。</param>
internal sealed record AiChatSessionEntry(
    string Id,
    string Title,
    DateTimeOffset UpdatedAt,
    int TurnCount,
    string? DocumentTitle,
    bool IsCurrent);

/// <summary>
/// AI 面板的会话编排：恢复活动会话、追加一轮问答、新建会话，以及侧栏需要的列表/切换/重命名/删除。
/// </summary>
/// <remarks>
/// 【为什么单独一类】这些决策（绑定文档、标题生成、是否串台）是纯逻辑，
/// 放在 Window 的 code-behind 里既没法离屏测试，也很容易和渲染代码互相纠缠。
/// 对话框只负责把 <see cref="Current"/> 画出来。
/// 【为什么 Current 在这里】侧栏切换、重命名、删除都会改变「当前会话」，
/// 如果让对话框自己另存一份，两个真相迟早漂移；因此所有写操作都经过本类。
/// </remarks>
internal sealed class AiChatSessionController
{
    /// <summary>标题上限：侧栏一行放得下，也避免首条消息整段灌进文件名。</summary>
    internal const int MaxTitleLength = 60;

    private readonly IAiChatSessionStore? _store;

    public AiChatSessionController(IAiChatSessionStore? store)
    {
        _store = store;
    }

    public AiChatSession? Current { get; private set; }

    public bool IsEnabled => _store is not null;

    /// <summary>恢复活动会话；绑定到别的文档时返回 null（避免打开 B 脚本看到 A 的对话）。</summary>
    public async Task<AiChatSession?> RestoreAsync(
        string? documentId,
        CancellationToken cancellationToken)
    {
        if (_store is null)
        {
            return null;
        }

        var activeId = await _store.GetActiveSessionIdAsync(cancellationToken).ConfigureAwait(true);
        if (activeId is null)
        {
            return null;
        }

        var session = await _store.LoadAsync(activeId, cancellationToken).ConfigureAwait(true);
        if (session is null)
        {
            return null;
        }

        if (!string.IsNullOrEmpty(session.DocumentId) &&
            !string.Equals(session.DocumentId, documentId, StringComparison.Ordinal))
        {
            return null;
        }

        Current = session;
        return session;
    }

    /// <summary>把一轮问答写回会话；没有会话时先按首条消息创建。</summary>
    public async Task<AiChatSession?> AppendAsync(
        string? documentId,
        string? documentTitle,
        string userMessage,
        string assistantMessage,
        CancellationToken cancellationToken)
    {
        if (_store is null || assistantMessage.Length == 0)
        {
            return null;
        }

        var session = Current ?? await _store
            .CreateAsync(TitleFor(userMessage), documentId, documentTitle, cancellationToken)
            .ConfigureAwait(true);

        var now = DateTimeOffset.UtcNow;
        var turns = session.Turns.ToList();
        turns.Add(new AiChatTurn("user", userMessage, now));
        turns.Add(new AiChatTurn("assistant", assistantMessage, now));
        session = session with
        {
            Turns = turns,
            UpdatedAt = now,
            DocumentId = documentId ?? session.DocumentId,
            DocumentTitle = documentTitle ?? session.DocumentTitle,
        };

        await _store.SaveAsync(session, cancellationToken).ConfigureAwait(true);
        await _store.SetActiveSessionIdAsync(session.Id, cancellationToken).ConfigureAwait(true);
        Current = session;
        return session;
    }

    /// <summary>新建会话只清指针：空会话没有价值，等第一条消息再落盘。</summary>
    public async Task ResetAsync(CancellationToken cancellationToken)
    {
        Current = null;
        if (_store is not null)
        {
            await _store.SetActiveSessionIdAsync(null, cancellationToken).ConfigureAwait(true);
        }
    }

    /// <summary>侧栏列表：按更新时间倒序，并且标出当前活动会话。</summary>
    public async Task<IReadOnlyList<AiChatSessionEntry>> ListAsync(
        string untitledTitle,
        CancellationToken cancellationToken)
    {
        if (_store is null)
        {
            return [];
        }

        var summaries = await _store.ListAsync(cancellationToken).ConfigureAwait(true);
        return summaries
            .OrderByDescending(summary => summary.UpdatedAt)
            .Select(summary => new AiChatSessionEntry(
                summary.Id,
                string.IsNullOrWhiteSpace(summary.Title) ? untitledTitle : summary.Title,
                summary.UpdatedAt,
                summary.TurnCount,
                summary.DocumentTitle,
                string.Equals(summary.Id, Current?.Id, StringComparison.Ordinal)))
            .ToList();
    }

    /// <summary>切换到别的会话：同时把活动指针挪过去，下次打开面板才不会回到旧会话。</summary>
    public async Task<AiChatSession?> OpenAsync(string id, CancellationToken cancellationToken)
    {
        if (_store is null)
        {
            return null;
        }

        var session = await _store.LoadAsync(id, cancellationToken).ConfigureAwait(true);
        if (session is null)
        {
            return null;
        }

        await _store.SetActiveSessionIdAsync(session.Id, cancellationToken).ConfigureAwait(true);
        Current = session;
        return session;
    }

    /// <summary>
    /// 重命名：存储层没有单独的改名接口，改标题就是一次 Save。
    /// 空白标题直接拒绝（返回 null、不落盘），否则侧栏会出现无法辨认的空行。
    /// </summary>
    public async Task<AiChatSession?> RenameAsync(
        string id,
        string title,
        CancellationToken cancellationToken)
    {
        if (_store is null)
        {
            return null;
        }

        var normalized = NormalizeTitle(title);
        if (normalized.Length == 0)
        {
            return null;
        }

        var session = string.Equals(Current?.Id, id, StringComparison.Ordinal)
            ? Current
            : await _store.LoadAsync(id, cancellationToken).ConfigureAwait(true);
        if (session is null)
        {
            return null;
        }

        var updated = session with { Title = normalized };
        await _store.SaveAsync(updated, cancellationToken).ConfigureAwait(true);
        if (string.Equals(Current?.Id, id, StringComparison.Ordinal))
        {
            Current = updated;
        }

        return updated;
    }

    /// <summary>删除会话；删掉的是当前会话时同时清空活动指针，避免下次打开指向已删除文件。</summary>
    public async Task<bool> DeleteAsync(string id, CancellationToken cancellationToken)
    {
        if (_store is null)
        {
            return false;
        }

        await _store.DeleteAsync(id, cancellationToken).ConfigureAwait(true);
        var wasCurrent = string.Equals(Current?.Id, id, StringComparison.Ordinal);
        if (wasCurrent)
        {
            Current = null;
        }

        var activeId = await _store.GetActiveSessionIdAsync(cancellationToken).ConfigureAwait(true);
        if (string.Equals(activeId, id, StringComparison.Ordinal))
        {
            await _store.SetActiveSessionIdAsync(null, cancellationToken).ConfigureAwait(true);
        }

        return true;
    }

    /// <summary>标题归一化：压平换行、去首尾空白、截断到上限。</summary>
    internal static string NormalizeTitle(string? title)
    {
        var flattened = (title ?? string.Empty).ReplaceLineEndings(" ").Trim();
        if (flattened.Length <= MaxTitleLength)
        {
            return flattened;
        }

        return flattened[..MaxTitleLength];
    }

    /// <summary>按首条消息生成会话标题。</summary>
    internal static string TitleFor(string message)
    {
        var title = NormalizeTitle(message);
        if (title.Length == 0)
        {
            return "Session";
        }

        return title.Length <= 40 ? title : title[..40];
    }
}
