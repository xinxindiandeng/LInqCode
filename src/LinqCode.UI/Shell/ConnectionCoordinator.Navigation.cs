using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using LinqCode.Abstractions.Connections;
using LinqCode.Abstractions.Database;
using LinqCode.Abstractions.Schema;
using LinqCode.Core.Queries;
using LinqCode.Localization;
using LinqCode.UI.Dialogs;
using LinqCode.UI.Schema;
using Microsoft.Win32;

namespace LinqCode.UI.Shell;

internal sealed partial class ConnectionCoordinator
{
    // 结构树导航：把选中的节点解析成表/视图并切到对应页签。
    /// <summary>双击 Schema 节点时把对象名追加到当前查询，便于快速引用。</summary>
    public void ActivateNode(SchemaNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (_host.SelectedTab is not { } tab)
        {
            return;
        }

        tab.Code = string.IsNullOrWhiteSpace(tab.Code)
            ? node.Name
            : tab.Code.TrimEnd() + Environment.NewLine + node.Name;
        _host.StatusText = node.Name;
    }
}
