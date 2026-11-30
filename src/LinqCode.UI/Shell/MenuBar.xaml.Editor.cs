using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using LinqCode.Core.Queries;
using LinqCode.Core.Results;
using LinqCode.Core.Text;
using LinqCode.UI.Localization;

namespace LinqCode.UI.Shell;

public partial class MenuBar : UserControl
{
    // 编辑器动作：菜单项 → 动作名 → 具体实现。动作表与执行器必须同片。
    private async void OnEditorActionClicked(object sender, System.Windows.RoutedEventArgs e)
    {
        if (sender is not MenuItem { Tag: string action } || ActiveEditor() is not { } editor)
        {
            return;
        }

        try
        {
            await InvokeEditorActionAsync(editor, action);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // async void 没有调用方能接住异常：兜底上报，避免一个菜单动作把整个进程带崩。
            (DataContext as MainViewModel)?.ReportUiError(ex, "EditorAction");
        }
    }

    private static async Task InvokeEditorActionAsync(Editor.CodeEditor editor, string action)
    {
        switch (action)
        {
            case "Format":
                await editor.FormatAsync();
                break;
            case "ShowCodeFix":
                await editor.ShowCodeFixesAsync();
                break;
            case "GoToDefinition":
                await editor.GoToDefinitionAsync();
                break;
            case "FindReferences":
                await editor.FindReferencesAsync();
                break;
            case "GoToMember":
                await editor.GoToMemberAsync();
                break;
            case "GoToNextMember":
                await editor.GoToNextMemberAsync();
                break;
            case "GoToPreviousMember":
                await editor.GoToPreviousMemberAsync();
                break;
            case "GoToNextError":
                await editor.GoToNextErrorAsync();
                break;
            case "GoToPreviousError":
                await editor.GoToPreviousErrorAsync();
                break;
            case "ExecuteSelection":
                // 选中文本在编辑器里，运行在视图模型里：这一步是两者唯一的接线处。
                if (System.Windows.Window.GetWindow(editor)?.DataContext is MainViewModel viewModel)
                {
                    await viewModel.RunSelectionAsync(editor.GetSelectedText());
                }

                break;
            case "BenchmarkSelected":
                if (System.Windows.Window.GetWindow(editor)?.DataContext is MainViewModel benchShell)
                {
                    var wrapped = BenchmarkCode.Wrap(editor.GetSelectedText());
                    benchShell.StatusText = wrapped.Length > 0 && editor.InsertTextAtCaret(wrapped)
                        ? LocalizationHub.Current?["Status.BenchmarkWrapped"] ?? "已把所选代码包进基准测试"
                        : LocalizationHub.Current?["Status.NothingSelected"] ?? "请先选中要基准的代码";
                }

                break;
            case "CopyMarkdown":
                // 语言标签跟着当前文档走：SQL 用 sql，其余 C# 形态用 csharp。
                if (System.Windows.Window.GetWindow(editor)?.DataContext is MainViewModel shell)
                {
                    var kind = shell.SelectedTab?.Document.Header.Kind ?? QueryKind.Statements;
                    shell.StatusText = editor.CopySelectionAsMarkdown(kind)
                        ? LocalizationHub.Current?["Status.CopiedMarkdown"] ?? "已把所选代码复制为 Markdown 代码块"
                        : LocalizationHub.Current?["Status.NothingSelected"] ?? "请先选中要复制的代码";
                }

                break;
            case "CopyFilePath":
                // 路径在标签上而不是编辑器里：未保存的查询没有路径，提示先保存。
                if (System.Windows.Window.GetWindow(editor)?.DataContext is MainViewModel pathShell)
                {
                    var path = pathShell.SelectedTab?.FilePath;
                    if (string.IsNullOrEmpty(path))
                    {
                        pathShell.StatusText = LocalizationHub.Current?["Status.NoFilePath"] ?? "请先保存查询再复制路径";
                        break;
                    }

                    System.Windows.Clipboard.SetText(path);
                    pathShell.StatusText = LocalizationHub.Current?["Status.CopiedFilePath"] ?? "已复制文件路径";
                }

                break;
            case "PasteEscaped":
                if (System.Windows.Window.GetWindow(editor)?.DataContext is MainViewModel pasteShell)
                {
                    pasteShell.StatusText = editor.PasteAsEscapedString()
                        ? LocalizationHub.Current?["Status.PastedEscaped"] ?? "已按转义字符串粘贴"
                        : LocalizationHub.Current?["Status.ClipboardEmpty"] ?? "剪贴板里没有文本";
                }

                break;
            default:
                if (SyncEditorActions.TryGetValue(action, out var apply))
                {
                    apply(editor);
                }

                break;
        }
    }
}
