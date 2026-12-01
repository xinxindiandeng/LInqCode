using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Folding;
using ICSharpCode.AvalonEdit.Highlighting;
using LinqCode.Abstractions.Ai;
using LinqCode.Abstractions.Semantic;
using LinqCode.Abstractions.Snippets;
using LinqCode.Core.Text;
using TextSearch = LinqCode.Core.Text.TextSearch;
using LinqCode.UI.Dialogs;
using LinqCode.UI.Themes;

namespace LinqCode.UI.Editor;

public partial class CodeEditor
{
    private void OnBreakpointsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e) => SyncBreakpoints();

    private void SyncBreakpoints()
    {
        IEnumerable<int> lines = (IEnumerable<int>?)Breakpoints ?? Array.Empty<int>();
        _breakpointMargin.SetBreakpoints(lines, VerifiedBreakpoints, DisabledBreakpoints);
    }

    private void OnBreakpointLineClicked(object? sender, int line)
    {
        EditorBox.TextArea.Caret.Line = line;
        ToggleBreakpoint(line);
    }

    public void ToggleBreakpoint(int line)
    {
        if (line < 1 || line > EditorBox.Document.LineCount)
        {
            return;
        }

        // 已禁用的断点不在启用集合里：再点一次应当删掉它，而不是加出一个重复断点。
        if (DisabledBreakpoints is { } disabled && disabled.Remove(line))
        {
            return;
        }

        if (Breakpoints is not { } breakpoints)
        {
            return;
        }

        var existing = breakpoints.IndexOf(line);
        if (existing >= 0)
        {
            breakpoints.RemoveAt(existing);
            return;
        }

        // 空行没有可执行代码，调试器永远不会命中它，直接拒绝下断点。
        var documentLine = EditorBox.Document.GetLineByNumber(line);
        if (string.IsNullOrWhiteSpace(EditorBox.Document.GetText(documentLine.Offset, documentLine.Length)))
        {
            return;
        }

        var index = 0;
        while (index < breakpoints.Count && breakpoints[index] < line)
        {
            index++;
        }

        breakpoints.Insert(index, line);
    }

    private void ApplyExecutionLine(int line)
    {
        _markerService.RemoveAll(marker => marker.MarkerType == TextMarkerType.ExecutionLine);
        if (line < 1 || line > EditorBox.Document.LineCount)
        {
            return;
        }

        var documentLine = EditorBox.Document.GetLineByNumber(line);
        EditorBox.ScrollToLine(line);
        if (documentLine.Offset >= EditorBox.Document.TextLength)
        {
            return;
        }

        var length = Math.Min(Math.Max(1, documentLine.Length), EditorBox.Document.TextLength - documentLine.Offset);
        _markerService.Create(documentLine.Offset, length, TextMarkerType.ExecutionLine);
    }

    private void OnCaretPositionChanged(object? sender, EventArgs e)
    {
        // 光标移动即代表用户在别处写代码，贴在旧位置的幽灵文本必须收掉。
        HideAiCompletion();
        var caret = EditorBox.TextArea.Caret;
        CaretPositionChanged?.Invoke(this, new CaretPosition(Math.Max(1, caret.Line), Math.Max(1, caret.Column)));

        // 方向键/鼠标把插入符移到另一个实参上时，提示要跟着换参数。
        ScheduleParameterHint();
    }

}
