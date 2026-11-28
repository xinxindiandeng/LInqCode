using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Folding;
using ICSharpCode.AvalonEdit.Highlighting;
using LinqCode.Abstractions.Execution;
using LinqCode.Abstractions.Semantic;
using LinqCode.Abstractions.Snippets;
using LinqCode.Core.Text;
using TextSearch = LinqCode.Core.Text.TextSearch;
using LinqCode.UI.Dialogs;
using LinqCode.UI.Themes;

namespace LinqCode.UI.Editor;

public partial class CodeEditor
{
    private void ScheduleDiagnostics()
    {
        _diagnosticsCts?.Cancel();
        _diagnosticsCts?.Dispose();
        _diagnosticsCts = null;

        var service = SemanticService;
        if (service is null)
        {
            _markerService.RemoveAll(marker => IsDiagnostic(marker.MarkerType));
            return;
        }

        var cts = new CancellationTokenSource();
        _diagnosticsCts = cts;
        _ = RunDiagnosticsAsync(service, cts);
    }

    private async Task RunDiagnosticsAsync(ISemanticService service, CancellationTokenSource cts)
    {
        try
        {
            await Task.Delay(350, cts.Token);
            var snapshot = Snapshot;
            if (snapshot.Document.Code.Length == 0)
            {
                _markerService.RemoveAll(marker => IsDiagnostic(marker.MarkerType));
                return;
            }

            var diagnostics = await service.GetDiagnosticsAsync(snapshot, cts.Token);
            if (cts.IsCancellationRequested)
            {
                return;
            }

            _markerService.RemoveAll(marker => IsDiagnostic(marker.MarkerType));
            foreach (var diagnostic in diagnostics)
            {
                ApplyDiagnostic(diagnostic);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception)
        {
            // 语言服务失败不能影响输入。
        }
    }

    private void ApplyDiagnostic(DiagnosticInfo diagnostic)
    {
        var start = OffsetOf(diagnostic.StartLine, diagnostic.StartColumn);
        if (start < 0)
        {
            return;
        }

        var end = OffsetOf(diagnostic.EndLine, diagnostic.EndColumn);
        var length = end > start ? end - start : 1;
        if (start >= EditorBox.Document.TextLength)
        {
            return;
        }

        length = Math.Min(length, EditorBox.Document.TextLength - start);
        _markerService.Create(start, Math.Max(1, length), MapSeverity(diagnostic.Severity), diagnostic.Message);
    }

    private int OffsetOf(int lineNumber, int column)
    {
        var document = EditorBox.Document;
        if (document.LineCount == 0)
        {
            return -1;
        }

        var line = document.GetLineByNumber(Math.Clamp(lineNumber, 1, document.LineCount));
        return line.Offset + Math.Clamp(column - 1, 0, line.Length);
    }

    private static TextMarkerType MapSeverity(DiagnosticSeverity severity) => severity switch
    {
        DiagnosticSeverity.Error => TextMarkerType.Error,
        DiagnosticSeverity.Warning => TextMarkerType.Warning,
        DiagnosticSeverity.Info => TextMarkerType.Info,
        _ => TextMarkerType.None,
    };

    private static bool IsDiagnostic(TextMarkerType markerType) =>
        markerType is TextMarkerType.Error or TextMarkerType.Warning or TextMarkerType.Info;

    private void ApplyEdits(IReadOnlyList<TextEdit> edits)
    {
        if (edits.Count == 0)
        {
            return;
        }

        var document = EditorBox.Document;
        var caret = EditorBox.CaretOffset;
        document.UndoStack.StartUndoGroup();
        try
        {
            foreach (var edit in edits.OrderByDescending(item => item.Start))
            {
                if (edit.Start < 0 || edit.Length < 0 || edit.Start + edit.Length > document.TextLength)
                {
                    continue;
                }

                document.Replace(edit.Start, edit.Length, edit.NewText);
            }
        }
        finally
        {
            document.UndoStack.EndUndoGroup();
        }

        EditorBox.CaretOffset = Math.Clamp(caret, 0, document.TextLength);
    }

}
