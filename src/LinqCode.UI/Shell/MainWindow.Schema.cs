using System.Windows;
using LinqCode.Abstractions.Schema;
using LinqCode.UI.Schema;

namespace LinqCode.UI.Shell;

// 左侧 schema 树：节点激活与右键命令，两件事共用一个 async void 兜底。
public partial class MainWindow
{

    private void OnSchemaNodeActivated(object? sender, SchemaNode node)
    {
        if (DataContext is MainViewModel viewModel)
        {
            viewModel.ActivateSchemaNode(node);
        }
    }

    private async void OnSchemaCommandRequested(object? sender, SchemaCommandRequestedEventArgs e)
    {
        if (DataContext is not MainViewModel viewModel)
        {
            return;
        }

        try
        {
            await viewModel.ExecuteSchemaCommandAsync(e.Command, e.Node);
        }
        catch (Exception)
        {
            // 对话框/驱动异常已在协调器里落到状态栏；这里兜住异步事件，避免 Dispatcher 未处理。
        }
    }
}