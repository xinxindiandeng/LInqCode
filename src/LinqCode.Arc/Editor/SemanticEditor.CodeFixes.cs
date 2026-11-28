using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using AvaloniaEdit;
using AvaloniaEdit.CodeCompletion;
using AvaloniaEdit.Document;
using AvaloniaEdit.Editing;
using LinqCode.Abstractions.Execution;
using LinqCode.Abstractions.Semantic;
using LinqCode.Arc.Dialogs;
using LinqCode.Arc.Localization;
using LinqCode.Arc.Services.Documents;
using LinqCode.Core.Text;

namespace LinqCode.Arc.Editor;

public sealed partial class SemanticEditor
{
    /// <summary>代码修复（Ctrl+.）：列出光标处诊断的修复，选中后应用编辑。</summary>
    public async Task ShowCodeFixesAsync()
    {
        if (_document is not { SemanticService: { } service } document || document.IsSqlQuery)
        {
            return;
        }

        _completion?.Hide();
        CloseSignature();
        CloseQuickInfo();

        IReadOnlyList<CodeFixInfo> fixes;
        try
        {
            fixes = await service
                .GetCodeFixesAsync(document.CreateSnapshot(), _editor.CaretOffset, CancellationToken.None)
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
            Loc("Dialog.CodeFix.Title"),
            ArcLocalizationHub.Current?.Format("Dialog.CodeFix.Count", fixes.Count));

        if (TopLevel.GetTopLevel(_editor) is not Window owner)
        {
            dialog.Show();
            return;
        }

        await dialog.ShowDialog(owner).ConfigureAwait(true);
        if (dialog.SelectedRange is { } choice)
        {
            ApplyEdits(fixes[choice.Start].Edits);
        }
    }

    private static string DescribeCodeFix(CodeFixInfo fix)
    {
        var key = fix.Kind == CodeFixKind.QualifyName
            ? "Dialog.CodeFix.QualifyName"
            : "Dialog.CodeFix.RemoveUnusedVariable";
        return ArcLocalizationHub.Current?.Format(key, fix.Detail) ?? fix.Detail;
    }
}
