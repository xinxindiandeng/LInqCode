using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using LinqCode.Arc.Assets;
using LinqCode.Arc.Dialogs;
using LinqCode.Arc.Diagnostics;
using LinqCode.Arc.Localization;
using LinqCode.Arc.Services.Documents;
using LinqCode.Arc.Services.Mvvm;
using LinqCode.Arc.Services.Plugins;
using LinqCode.Core.Tools;

// TKCode.Arc 里也有 Button（它的设计系统按钮），与 Avalonia.Controls.Button 同名；
// 这里只需要主题接口，用别名引进来，避免每个类型前都写全名。
using ArcAppearance = TKCode.Arc.ArcAppearance;
using ArcTheme = TKCode.Arc.ArcTheme;

namespace LinqCode.Arc.Shell;

public partial class MainWindow
{
    // ------------------------------------------------------------------ 编辑动作

    private void OnUndoClick(object? sender, RoutedEventArgs e) => ActiveDocumentPane()?.Undo();

    private void OnRedoClick(object? sender, RoutedEventArgs e) => ActiveDocumentPane()?.Redo();

    private void OnCutClick(object? sender, RoutedEventArgs e) => ActiveDocumentPane()?.Cut();

    private void OnCopyClick(object? sender, RoutedEventArgs e) => ActiveDocumentPane()?.Copy();

    private void OnCopyMarkdownClick(object? sender, RoutedEventArgs e)
    {
        if (ActiveDocumentPane() is not { } pane)
        {
            return;
        }

        var copied = pane.CopySelectionAsMarkdown();
        (_shell?.Documents.SelectedDocument)?.ReportStatus(copied
            ? ArcLocalizationHub.Current?["Status.CopiedMarkdown"] ?? "已把所选代码复制为 Markdown 代码块"
            : ArcLocalizationHub.Current?["Status.NothingSelected"] ?? "请先选中要复制的代码");
    }

    private void OnPasteClick(object? sender, RoutedEventArgs e) => ActiveDocumentPane()?.Paste();

    private void OnCopyFilePathClick(object? sender, RoutedEventArgs e)
    {
        if (_shell?.Documents.SelectedDocument is not { } document)
        {
            return;
        }

        // 未保存的查询没有路径：提示先保存，而不是往剪贴板里放个空串。
        if (string.IsNullOrEmpty(document.FilePath))
        {
            document.ReportStatus(ArcLocalizationHub.Current?["Status.NoFilePath"] ?? "请先保存查询再复制路径");
            return;
        }

        new Platform.AvaloniaClipboardBackend().SetText(document.FilePath);
        document.ReportStatus(ArcLocalizationHub.Current?["Status.CopiedFilePath"] ?? "已复制文件路径");
    }

    private void OnPasteEscapedClick(object? sender, RoutedEventArgs e)
    {
        if (ActiveDocumentPane() is not { } pane)
        {
            return;
        }

        var pasted = pane.PasteAsEscapedString();
        (_shell?.Documents.SelectedDocument)?.ReportStatus(pasted
            ? ArcLocalizationHub.Current?["Status.PastedEscaped"] ?? "已按转义字符串粘贴"
            : ArcLocalizationHub.Current?["Status.ClipboardEmpty"] ?? "剪贴板里没有文本");
    }

    private void OnSelectAllClick(object? sender, RoutedEventArgs e) => ActiveDocumentPane()?.SelectAll();

    private void OnDuplicateLineClick(object? sender, RoutedEventArgs e) => ActiveDocumentPane()?.DuplicateSelectedLines();

    private void OnMoveLineUpClick(object? sender, RoutedEventArgs e) => ActiveDocumentPane()?.MoveSelectedLines(-1);

    private void OnMoveLineDownClick(object? sender, RoutedEventArgs e) => ActiveDocumentPane()?.MoveSelectedLines(1);

    private void OnToggleCommentClick(object? sender, RoutedEventArgs e) => ActiveDocumentPane()?.ToggleComment();

    private void OnCommentClick(object? sender, RoutedEventArgs e) => ActiveDocumentPane()?.CommentLines();

    private void OnBracifyClick(object? sender, RoutedEventArgs e) => ActiveDocumentPane()?.BracifyLines();

    private void OnUncommentClick(object? sender, RoutedEventArgs e) => ActiveDocumentPane()?.UncommentLines();

    private void OnExecuteSelectionClick(object? sender, RoutedEventArgs e) =>
        _ = (ActiveDocumentPane()?.RunSelectionAsync() ?? Task.CompletedTask);

}
