using System.Collections.ObjectModel;
using LinqCode.Abstractions.Ai;
using LinqCode.Abstractions.Debugging;
using LinqCode.Abstractions.Execution;
using LinqCode.Abstractions.Inspection;
using LinqCode.Abstractions.NuGet;
using LinqCode.Abstractions.Semantic;
using LinqCode.Arc.Localization;
using LinqCode.Arc.Services.Ai;
using LinqCode.Arc.Services.Connections;
using LinqCode.Arc.Services.Mvvm;
using LinqCode.Core.Queries;

namespace LinqCode.Arc.Services.Documents;

public sealed partial class ArcDocumentHost : ObservableObject
{
    // 关闭：单个/全部/未修改的批量关闭，最后统一释放会话。
    /// <summary>关闭全部标签；关完后由 <see cref="CloseAsync"/> 的既有规则补一个空白文档。</summary>
    public async Task CloseAllAsync()
    {
        foreach (var document in Documents.ToArray())
        {
            await CloseAsync(document).ConfigureAwait(true);
        }
    }

    /// <summary>只关没有改动的标签，至少保留一个。</summary>
    public async Task CloseUnmodifiedAsync()
    {
        foreach (var document in Documents.Where(candidate => !candidate.IsDirty).ToArray())
        {
            if (Documents.Count <= 1)
            {
                break;
            }

            await CloseAsync(document).ConfigureAwait(true);
        }
    }

    /// <summary>
    /// 关闭一个标签：先释放它的宿主会话，再决定新的选中项。
    /// </summary>
    /// <remarks>
    /// 选中项只在「关的正是当前标签」时才改：关后台标签不该把用户的视线拽走。
    /// 索引取 <c>min(原位置, 数量-1)</c>，于是关中间的标签会自然落到它右边那个。
    /// </remarks>
    public async Task CloseAsync(ArcDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);

        if (document.IsDirty && ConfirmClose is { } confirm
            && !await confirm(document).ConfigureAwait(true))
        {
            return;
        }

        var index = Documents.IndexOf(document);
        if (index < 0)
        {
            return;
        }

        var wasSelected = ReferenceEquals(SelectedDocument, document);
        await document.DisposeSessionAsync().ConfigureAwait(true);
        Documents.RemoveAt(index);
        RaiseDocumentCountChanged();

        if (Documents.Count == 0)
        {
            // 关掉最后一个：补一个空白标签，而不是留一个没有编辑器的窗口。
            NewDocument();
            return;
        }

        if (wasSelected)
        {
            SelectedDocument = Documents[Math.Min(index, Documents.Count - 1)];
        }
    }

    /// <summary>关窗时统一释放：每个文档各有一个进程内会话。</summary>
    public async Task DisposeAllAsync()
    {
        foreach (var document in Documents.ToArray())
        {
            await document.DisposeSessionAsync().ConfigureAwait(false);
        }
    }
}
