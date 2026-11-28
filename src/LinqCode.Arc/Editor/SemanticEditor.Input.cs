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
    // ------------------------------------------------------------------ 输入与编辑

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Space && e.KeyModifiers == KeyModifiers.Control)
        {
            e.Handled = true;
            _ = ShowCompletionAsync(CompletionMode.Context);
            return;
        }

        if (e.Key == Key.F12 && e.KeyModifiers == KeyModifiers.Shift)
        {
            e.Handled = true;
            _ = FindReferencesAsync();
            return;
        }

        if (e.Key == Key.F12 && e.KeyModifiers == KeyModifiers.None)
        {
            e.Handled = true;
            _ = GoToDefinitionAsync();
            return;
        }

        if (e.Key == Key.M && e.KeyModifiers == (KeyModifiers.Control | KeyModifiers.Shift))
        {
            e.Handled = true;
            _ = GoToMemberAsync();
            return;
        }

        if (e.Key == Key.OemCloseBrackets && e.KeyModifiers == KeyModifiers.Control)
        {
            e.Handled = true;
            GoToMatchingBracket();
            return;
        }

        if (e.Key == Key.F8 && e.KeyModifiers == KeyModifiers.Shift)
        {
            e.Handled = true;
            _ = GoToPreviousErrorAsync();
            return;
        }

        if ((e.Key == Key.Down || e.Key == Key.Up)
            && e.KeyModifiers == (KeyModifiers.Control | KeyModifiers.Shift))
        {
            e.Handled = true;
            _ = (e.Key == Key.Down ? GoToNextMemberAsync() : GoToPreviousMemberAsync());
            return;
        }

        if (e.Key == Key.F8 && e.KeyModifiers == KeyModifiers.None)
        {
            e.Handled = true;
            _ = GoToNextErrorAsync();
            return;
        }

        if (e.Key == Key.OemPeriod && e.KeyModifiers == KeyModifiers.Control)
        {
            e.Handled = true;
            _ = ShowCodeFixesAsync();
            return;
        }

        if (e.Key == Key.F2 && e.KeyModifiers == KeyModifiers.None)
        {
            e.Handled = true;
            _ = RenameAsync();
            return;
        }

        if (e.Key == Key.I && e.KeyModifiers == KeyModifiers.Control)
        {
            e.Handled = true;
            _ = ShowQuickInfoAsync();
            return;
        }

        if (e.Key == Key.F && e.KeyModifiers == (KeyModifiers.Control | KeyModifiers.Shift))
        {
            e.Handled = true;
            _ = FormatAsync();
            return;
        }

        if (e.Key == Key.Escape)
        {
            _suppressCompletion = true;
            CloseSignature();
            CloseQuickInfo();
        }
    }

    private void OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(_editor).Properties.IsLeftButtonPressed
            || !e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            return;
        }

        if (_editor.GetPositionFromPoint(e.GetPosition(_editor)) is not { } position)
        {
            return;
        }

        e.Handled = true;
        _editor.CaretOffset = _editor.Document.GetOffset(position.Line, position.Column);
        _ = GoToDefinitionAsync();
    }
}
