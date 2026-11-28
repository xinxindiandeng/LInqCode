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
    /// <summary>转到定义（F12 / Ctrl+点击）：源码直接跳，元数据弹出声明骨架。</summary>
    public async Task GoToDefinitionAsync()
    {
        if (_document is not { SemanticService: { } service } document || document.IsSqlQuery)
        {
            return;
        }

        _completion?.Hide();
        CloseSignature();
        CloseQuickInfo();

        DefinitionResult result;
        try
        {
            result = await service
                .GetDefinitionAsync(document.CreateSnapshot(), _editor.CaretOffset, CancellationToken.None)
                .ConfigureAwait(true);
        }
        catch (Exception)
        {
            return;
        }

        if (result.IsEmpty)
        {
            return;
        }

        if (result.Kind == DefinitionKind.Source)
        {
            GoToSpan(result.Range);
            return;
        }

        var dialog = new DeclarationDialog(result);
        if (TopLevel.GetTopLevel(_editor) is Window owner)
        {
            await dialog.ShowDialog(owner).ConfigureAwait(true);
        }
        else
        {
            dialog.Show();
        }
    }

    /// <summary>转到匹配的括号（Ctrl+]）：纯文本操作，不依赖语义服务。</summary>
    public void GoToMatchingBracket()
    {
        var match = BracketMatcher.FindMatch(_editor.Text, _editor.CaretOffset);
        if (match < 0)
        {
            return;
        }

        _editor.Select(match, 1);
        _editor.CaretOffset = match;
        if (_editor.Document.LineCount > 0)
        {
            _editor.ScrollToLine(_editor.Document.GetLineByOffset(match).LineNumber);
        }

        _editor.Focus();
    }

    private void GoToSpan(SourceRange range)
    {
        var document = _editor.Document;
        var start = Math.Clamp(range.Start, 0, document.TextLength);
        var length = Math.Clamp(range.Length, 0, document.TextLength - start);
        _editor.Select(start, length);
        _editor.CaretOffset = start;
        if (document.LineCount > 0)
        {
            _editor.ScrollToLine(document.GetLineByOffset(start).LineNumber);
        }

        _editor.Focus();
    }
}
