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
    // 传输方式联动：stdio 与 http 的字段可见性由这里决定。
    private void UpdateTransportVisibility()
    {
        var stdio = string.Equals(
            SelectedTransport(),
            AiMcpTransport.Stdio,
            StringComparison.OrdinalIgnoreCase);
        var visible = stdio ? Visibility.Visible : Visibility.Collapsed;
        StdioPanel.Visibility = visible;
        ArgumentsPanel.Visibility = visible;
        WorkingDirectoryPanel.Visibility = visible;
        EndpointPanel.Visibility = stdio ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OnTransportChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressTransport)
        {
            return;
        }

        UpdateTransportVisibility();
    }

    private void OnServerSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressSelection)
        {
            return;
        }

        SyncFromSelection();
    }
}
