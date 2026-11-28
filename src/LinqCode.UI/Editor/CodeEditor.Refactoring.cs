using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Folding;
using ICSharpCode.AvalonEdit.Highlighting;
using LinqCode.Abstractions.Semantic;
using LinqCode.Abstractions.Snippets;
using LinqCode.Core.Text;
using TextSearch = LinqCode.Core.Text.TextSearch;
using LinqCode.UI.Dialogs;
using LinqCode.UI.Localization;
using LinqCode.UI.Themes;

namespace LinqCode.UI.Editor;

public partial class CodeEditor
{
    public async Task FormatAsync()
    {
        var service = SemanticService;
        if (service is null)
        {
            return;
        }

        IReadOnlyList<TextEdit> edits;
        try
        {
            edits = await service.FormatAsync(Snapshot, CancellationToken.None);
        }
        catch (Exception)
        {
            return;
        }

        ApplyEdits(edits);
    }

    public async Task RenameAsync()
    {
        var service = SemanticService;
        if (service is null)
        {
            return;
        }

        var dialog = new RenameDialog(EditorBox.SelectedText) { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        RenameResult result;
        try
        {
            result = await service.RenameAsync(
                Snapshot,
                EditorBox.CaretOffset,
                dialog.NewName,
                CancellationToken.None);
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "LinqCode", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (!result.Success)
        {
            MessageBox.Show(
                result.ErrorMessage ?? LocalizationHub.Current?["Editor.RenameFailed"] ?? "Rename failed.",
                "LinqCode",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        ApplyEdits(result.Edits);
    }

    /// <summary>代码修复（Ctrl+.）：列出光标处诊断的修复，选中后应用编辑。</summary>
    public async Task ShowCodeFixesAsync()
    {
        var service = SemanticService;
        if (service is null)
        {
            return;
        }

        _completion.Close();
        _parameterHint.Hide();
        ClearNavigationAffordance();

        IReadOnlyList<CodeFixInfo> fixes;
        try
        {
            fixes = await service.GetCodeFixesAsync(Snapshot, EditorBox.CaretOffset, CancellationToken.None)
                .ConfigureAwait(true);
        }
        catch (Exception)
        {
            // 语义服务失败不打断编辑：这里只是可选建议。
            return;
        }

        if (fixes.Count == 0)
        {
            return;
        }

        // 复用引用列表当选择器：Range.Start 里塞下标，选中后按它取回修复（列表只回传 SelectedRange）。
        var items = new List<ReferenceListItem>(fixes.Count);
        for (var index = 0; index < fixes.Count; index++)
        {
            items.Add(new ReferenceListItem(string.Empty, DescribeCodeFix(fixes[index]), new SourceRange(index, 0)));
        }

        var dialog = new FindReferencesDialog(
            items,
            LocalizationHub.Current?["Dialog.CodeFix.Title"],
            LocalizationHub.Current?.Format("Dialog.CodeFix.Count", fixes.Count))
        {
            Owner = Window.GetWindow(this),
        };

        if (dialog.ShowDialog() == true && dialog.SelectedRange is { } choice)
        {
            ApplyEdits(fixes[choice.Start].Edits);
        }
    }

    private static string DescribeCodeFix(CodeFixInfo fix)
    {
        var key = fix.Kind == CodeFixKind.QualifyName
            ? "Dialog.CodeFix.QualifyName"
            : "Dialog.CodeFix.RemoveUnusedVariable";
        return LocalizationHub.Current?.Format(key, fix.Detail) ?? fix.Detail;
    }

}
