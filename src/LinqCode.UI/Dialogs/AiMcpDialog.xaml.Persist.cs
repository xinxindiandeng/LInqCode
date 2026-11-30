using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using LinqCode.Abstractions.Collections;
using LinqCode.Abstractions.Ai;
using LinqCode.UI.Localization;
using LinqCode.UI.Themes;

namespace LinqCode.UI.Dialogs;

public partial class AiMcpDialog : Window
{
    // 落盘：草稿校验 → 写设置 → 回读刷新列表。写入失败必须保留用户输入。
    private async Task<bool> SaveDraftAsync()
    {
        var draft = CollectDraft();
        if (draft.Validate() is { } error)
        {
            SetStatus(error, error: true);
            return false;
        }

        var updated = draft.ToConfig();
        var next = AiMcpServerDraft.Upsert(_servers, updated, _editingId);
        var index = IndexOf(next, updated);
        if (!await PersistAsync(next).ConfigureAwait(true))
        {
            return false;
        }

        // 配置变了就让运行时断开旧连接：否则改了启动命令，仍在跑的是上一个进程。
        if (_runtime is not null)
        {
            try
            {
                await _runtime.ReloadAsync(CancellationToken.None).ConfigureAwait(true);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                SetStatus(exception.Message, error: true);
            }
        }

        await LoadAsync(index).ConfigureAwait(true);
        return true;
    }

    private async Task<bool> PersistAsync(IReadOnlyList<AiMcpServerConfig> servers)
    {
        try
        {
            await _settings.SaveAsync(servers, CancellationToken.None).ConfigureAwait(true);
            return true;
        }
        catch (Exception exception) when (
            exception is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            SetStatus(exception.Message, error: true);
            return false;
        }
    }

    private static int IndexOf(IReadOnlyList<AiMcpServerConfig> servers, AiMcpServerConfig target)
    {
        for (var index = 0; index < servers.Count; index++)
        {
            if (ReferenceEquals(servers[index], target))
            {
                return index;
            }
        }

        return Math.Max(0, servers.Count - 1);
    }
}
