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
    // 列表行模型：服务器配置在表格里的展示字段。
    /// <summary>列表行：配置 + 运行时状态；状态只用于展示，不会因展示而触发连接。</summary>
    private sealed class McpRow
    {
        public McpRow(
            AiMcpServerConfig config,
            AiMcpServerStatus? status,
            CompositeFormat toolCountFormat)
        {
            Config = config;
            Tools = status?.Tools ?? [];
            var state = status?.State ?? AiMcpServerState.Stopped;
            IsError = state == AiMcpServerState.Failed;
            Subtitle = string.Join(
                " · ",
                config.Transport,
                config.Enabled
                    ? L("Dialog.AI.McpState.On", "enabled")
                    : L("Dialog.AI.McpState.Off", "disabled"),
                StateLabel(state),
                status?.Error is { Length: > 0 } reason
                    ? reason
                    : string.Format(CultureInfo.CurrentCulture, toolCountFormat, Tools.Count));
        }

        public AiMcpServerConfig Config { get; }

        public IReadOnlyList<AiMcpToolInfo> Tools { get; }

        public string Title => Config.Name;

        public string Subtitle { get; }

        public bool IsError { get; }

        private static string StateLabel(AiMcpServerState state) => state switch
        {
            AiMcpServerState.Starting => L("Dialog.AI.McpState.Starting", "starting"),
            AiMcpServerState.Ready => L("Dialog.AI.McpState.Ready", "connected"),
            AiMcpServerState.Failed => L("Dialog.AI.McpState.Failed", "failed"),
            _ => L("Dialog.AI.McpState.Stopped", "stopped"),
        };
    }
}
