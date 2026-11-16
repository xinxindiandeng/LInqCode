using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using AvaloniaEdit;
using AvaloniaEdit.CodeCompletion;
using AvaloniaEdit.Document;
using AvaloniaEdit.Editing;
using Lp.Abstractions.Semantic;
using Lp.Arc.Dialogs;
using Lp.Arc.Localization;
using Lp.Arc.Services.Documents;

namespace Lp.Arc.Editor;

/// <summary>
/// 把 Roslyn 语义能力接到 AvaloniaEdit 上：补全、诊断、快速信息、转到定义、重命名、格式化、参数提示。
/// </summary>
/// <remarks>
/// 全部走 <see cref="ISemanticService"/>，这里只负责「什么时候问、结果画在哪」；
/// 消抖与请求代次用整数版本号，不用 CancellationTokenSource——省掉一组需要释放的字段。
/// 语言服务抛异常一律吞掉：输入不能因为补全失败而中断。
/// </remarks>
public sealed class SemanticEditor
{
    private const int DiagnosticsDelayMs = 350;
    private const int CompletionDelayMs = 150;
    private const int SignatureDelayMs = 200;
    private const int HoverDelayMs = 550;
    private const int MaxCompletionItems = 300;

    private readonly TextEditor _editor;
    private readonly DiagnosticRenderer _diagnostics;
    private ArcDocument? _document;

    private int _diagnosticsVersion;
    private int _completionVersion;
    private int _signatureVersion;
    private int _hoverVersion;

    private CompletionWindow? _completion;
    private OverloadInsightWindow? _signature;
    private bool _suppressCompletion;
    private bool _quickInfoOpen;
    private int _quickInfoOffset = -1;
    private string? _lastDiagnosticMessage;

    public SemanticEditor(TextEditor editor)
    {
        ArgumentNullException.ThrowIfNull(editor);
        _editor = editor;
        _diagnostics = new DiagnosticRenderer(editor.TextArea.TextView);
        editor.TextArea.TextView.BackgroundRenderers.Add(_diagnostics);

        editor.TextChanged += (_, _) => OnTextChanged();
        editor.TextArea.Caret.PositionChanged += (_, _) => OnCaretMoved();
        editor.TextArea.KeyDown += OnKeyDown;
        editor.TextArea.PointerPressed += OnPointerPressed;
        editor.PointerMoved += OnPointerMoved;
        editor.PointerExited += (_, _) => CloseQuickInfo();
    }

    /// <summary>切到另一个文档：清掉上一个文档的浮层与波浪线，并按新文档重新算诊断。</summary>
    public void SetDocument(ArcDocument? document)
    {
        if (_document is not null)
        {
            _document.ReferencesRestored -= OnReferencesRestored;
        }

        _document = document;
        if (_document is not null)
        {
            _document.ReferencesRestored += OnReferencesRestored;
        }

        _diagnostics.Clear();
        _lastDiagnosticMessage = null;
        _completion?.Hide();
        CloseSignature();
        CloseQuickInfo();

        if (document?.SemanticService is null)
        {
            return;
        }

        // 包引用还原之后补全才有意义；失败留给运行时变成可见的错误块，这里保持静默。
        _ = PreloadReferencesAsync(document);
        ScheduleDiagnostics();
    }

    /// <summary>文本变化（编辑器或文档回填都算）：诊断必刷，补全与参数提示按键入字符触发。</summary>
    public void OnTextChanged()
    {
        var document = _document;
        if (document is null || document.IsSqlQuery)
        {
            _diagnostics.Clear();
            return;
        }

        _signatureVersion++;
        ScheduleDiagnostics();

        var text = _editor.Text;
        var caret = Math.Clamp(_editor.CaretOffset, 0, text.Length);
        if (caret == 0)
        {
            return;
        }

        var typed = text[caret - 1];
        if (typed == '.')
        {
            _suppressCompletion = false;
            _ = ShowCompletionAsync(CompletionMode.Auto);
            return;
        }

        if ((char.IsLetterOrDigit(typed) || typed == '_') && !_suppressCompletion)
        {
            ScheduleCompletion();
        }

        if (typed == ')')
        {
            CloseSignature();
        }
        else if (typed is '(' or ',')
        {
            ScheduleSignature();
        }
    }

    /// <summary>光标移动：Esc 的抑制解除，并把光标处的诊断消息写进状态栏。</summary>
    public void OnCaretMoved()
    {
        _suppressCompletion = false;
        ReportDiagnosticAt(_editor.CaretOffset);
    }

    /// <summary>显式请求补全（Ctrl+Space）或菜单入口。</summary>
    public Task ShowCompletion() => ShowCompletionAsync(CompletionMode.Context);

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

    /// <summary>用语义服务的编辑结果重排当前文档（Ctrl+Shift+F）。</summary>
    public async Task FormatAsync()
    {
        if (_document is not { SemanticService: { } service } document || document.IsSqlQuery)
        {
            return;
        }

        IReadOnlyList<TextEdit> edits;
        try
        {
            edits = await service.FormatAsync(document.CreateSnapshot(), CancellationToken.None).ConfigureAwait(true);
        }
        catch (Exception)
        {
            return;
        }

        ApplyEdits(edits);
    }

    /// <summary>重命名光标处的符号（F2）：先问新名字，再整份应用语义服务的编辑。</summary>
    public async Task RenameAsync()
    {
        if (_document is not { SemanticService: { } service } document || document.IsSqlQuery)
        {
            return;
        }

        if (TopLevel.GetTopLevel(_editor) is not Window owner)
        {
            return;
        }

        var current = WordAt(_editor.CaretOffset);
        var dialog = new InputDialog(Loc("Editor.Rename") ?? "重命名", "新名称：", current);
        var newName = await dialog.ShowDialog<string?>(owner).ConfigureAwait(true);
        if (string.IsNullOrWhiteSpace(newName)
            || string.Equals(newName.Trim(), current, StringComparison.Ordinal))
        {
            return;
        }

        RenameResult result;
        try
        {
            result = await service
                .RenameAsync(document.CreateSnapshot(), _editor.CaretOffset, newName.Trim(), CancellationToken.None)
                .ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            await MessageDialog.ShowAsync(owner, ex.Message).ConfigureAwait(true);
            return;
        }

        if (!result.Success)
        {
            await MessageDialog.ShowAsync(
                    owner,
                    result.ErrorMessage ?? Loc("Editor.RenameFailed") ?? "重命名失败。")
                .ConfigureAwait(true);
            return;
        }

        ApplyEdits(result.Edits);
    }

    /// <summary>用键盘看当前符号的快速信息（Ctrl+I）；悬停版本见 <see cref="OnPointerMoved"/>。</summary>
    public async Task ShowQuickInfoAsync()
    {
        if (_document is not { SemanticService: { } service } document || document.IsSqlQuery)
        {
            return;
        }

        QuickInfoResult? info;
        try
        {
            info = await service
                .GetQuickInfoAsync(document.CreateSnapshot(), _editor.CaretOffset, CancellationToken.None)
                .ConfigureAwait(true);
        }
        catch (Exception)
        {
            return;
        }

        if (info is not null)
        {
            ShowQuickInfo(info, PlacementMode.Center);
        }
    }

    // ------------------------------------------------------------------ 补全

    private void ScheduleCompletion()
    {
        var version = ++_completionVersion;
        _ = ShowCompletionAfterDelayAsync(version);
    }

    private async Task ShowCompletionAfterDelayAsync(int version)
    {
        await Task.Delay(CompletionDelayMs).ConfigureAwait(true);
        if (version != _completionVersion || _suppressCompletion || _completion is not null)
        {
            return;
        }

        await ShowCompletionAsync(CompletionMode.Auto).ConfigureAwait(true);
    }

    private async Task ShowCompletionAsync(CompletionMode mode)
    {
        if (_document is not { SemanticService: { } service } document || document.IsSqlQuery)
        {
            return;
        }

        var version = ++_completionVersion;
        IReadOnlyList<CompletionItem> items;
        try
        {
            items = await service
                .GetCompletionsAsync(document.CreateSnapshot(), _editor.CaretOffset, CancellationToken.None, mode)
                .ConfigureAwait(true);
        }
        catch (Exception)
        {
            return;
        }

        if (version != _completionVersion)
        {
            return;
        }

        if (items.Count == 0)
        {
            _completion?.Hide();
            return;
        }

        OpenCompletion(items);
    }

    private void OpenCompletion(IReadOnlyList<CompletionItem> items)
    {
        var first = items[0];
        var document = _editor.Document;
        var start = Math.Clamp(first.ReplacementStart, 0, document.TextLength);
        var end = Math.Clamp(start + Math.Max(0, first.ReplacementLength), start, document.TextLength);

        _completion?.Hide();
        var window = new CompletionWindow(_editor.TextArea)
        {
            StartOffset = start,
            EndOffset = end,
            CloseWhenCaretAtBeginning = true,
        };

        // ponytail: 一次最多摆 300 项；语义服务已按 Rank 排好，这里不再二次排序。
        foreach (var item in items.Take(MaxCompletionItems))
        {
            window.CompletionList.CompletionData.Add(new CompletionEntry(item));
        }

        window.Closed += (_, _) =>
        {
            if (ReferenceEquals(_completion, window))
            {
                _completion = null;
            }
        };
        window.Show();
        _completion = window;
    }

    // ------------------------------------------------------------------ 参数提示

    private void ScheduleSignature()
    {
        var version = ++_signatureVersion;
        _ = ShowSignatureAfterDelayAsync(version);
    }

    private async Task ShowSignatureAfterDelayAsync(int version)
    {
        await Task.Delay(SignatureDelayMs).ConfigureAwait(true);
        if (version != _signatureVersion
            || _completion is not null
            || _document is not { SemanticService: { } service } document
            || document.IsSqlQuery)
        {
            return;
        }

        SignatureHelp help;
        try
        {
            help = await service
                .GetSignatureHelpAsync(document.CreateSnapshot(), _editor.CaretOffset, CancellationToken.None)
                .ConfigureAwait(true);
        }
        catch (Exception)
        {
            return;
        }

        if (version != _signatureVersion)
        {
            return;
        }

        if (help.IsEmpty)
        {
            CloseSignature();
            return;
        }

        CloseSignature();
        var window = new OverloadInsightWindow(_editor.TextArea)
        {
            Provider = new SignatureProvider(help),
        };
        window.Closed += (_, _) =>
        {
            if (ReferenceEquals(_signature, window))
            {
                _signature = null;
            }
        };
        window.Show();
        _signature = window;
    }

    private void CloseSignature() => _signature?.Hide();

    // ------------------------------------------------------------------ 诊断与快速信息

    private void ScheduleDiagnostics()
    {
        var version = ++_diagnosticsVersion;
        _ = RefreshDiagnosticsAsync(version);
    }

    private async Task RefreshDiagnosticsAsync(int version)
    {
        try
        {
            await Task.Delay(DiagnosticsDelayMs).ConfigureAwait(true);
            if (version != _diagnosticsVersion)
            {
                return;
            }

            if (_document is not { SemanticService: { } service } document
                || document.IsSqlQuery
                || document.Code.Length == 0)
            {
                _diagnostics.Clear();
                return;
            }

            var diagnostics = await service
                .GetDiagnosticsAsync(document.CreateSnapshot(), CancellationToken.None)
                .ConfigureAwait(true);
            if (version != _diagnosticsVersion)
            {
                return;
            }

            _diagnostics.Set(diagnostics);
        }
        catch (Exception)
        {
            // 语言服务失败不能影响输入：保留上一批波浪线，下一次编辑会再试。
        }
    }

    private void ReportDiagnosticAt(int offset)
    {
        if (_document is not { } document)
        {
            return;
        }

        foreach (var diagnostic in _diagnostics.Diagnostics)
        {
            var start = OffsetOf(diagnostic.StartLine, diagnostic.StartColumn);
            var end = OffsetOf(diagnostic.EndLine, diagnostic.EndColumn);
            if (offset < start || offset > Math.Max(start + 1, end))
            {
                continue;
            }

            if (!string.Equals(_lastDiagnosticMessage, diagnostic.Message, StringComparison.Ordinal))
            {
                _lastDiagnosticMessage = diagnostic.Message;
                document.ReportStatus($"{diagnostic.Id}: {diagnostic.Message}");
            }

            return;
        }

        _lastDiagnosticMessage = null;
    }

    private int OffsetOf(int line, int column)
    {
        var document = _editor.Document;
        if (document.LineCount == 0)
        {
            return -1;
        }

        var target = document.GetLineByNumber(Math.Clamp(line, 1, document.LineCount));
        return target.Offset + Math.Clamp(column - 1, 0, target.Length);
    }

    private void OnPointerMoved(object? sender, PointerEventArgs e)
    {
        if (_document?.SemanticService is null || _document.IsSqlQuery)
        {
            return;
        }

        var hoverPoint = e.GetPosition(_editor);
        var position = _editor.GetPositionFromPoint(hoverPoint);
        if (position is null)
        {
            return;
        }

        var offset = _editor.Document.GetOffset(position.Value.Location);
        if (_quickInfoOpen && offset >= _quickInfoOffset)
        {
            return;
        }

        var version = ++_hoverVersion;
        _ = ShowHoverInfoAsync(version, offset);
    }

    private async Task ShowHoverInfoAsync(int version, int offset)
    {
        try
        {
            await Task.Delay(HoverDelayMs).ConfigureAwait(true);
            if (version != _hoverVersion
                || _document is not { SemanticService: { } service } document
                || document.IsSqlQuery)
            {
                return;
            }

            var info = await service
                .GetQuickInfoAsync(document.CreateSnapshot(), offset, CancellationToken.None)
                .ConfigureAwait(true);
            if (version != _hoverVersion || info is null)
            {
                return;
            }

            var end = info.Start + Math.Max(1, info.Length);
            if (offset < info.Start || offset >= end)
            {
                return;
            }

            ShowQuickInfo(info, PlacementMode.Pointer);
        }
        catch (Exception)
        {
            // 悬停信息失败静默：它只是辅助，不该打断输入。
        }
    }

    private void ShowQuickInfo(QuickInfoResult info, PlacementMode placement)
    {
        var panel = new StackPanel { Spacing = 4, MaxWidth = 520 };
        panel.Children.Add(new TextBlock
        {
            Text = info.Text,
            FontFamily = new FontFamily("Cascadia Mono, Consolas, Menlo, monospace"),
            FontSize = 12,
        });

        if (!string.IsNullOrWhiteSpace(info.QualifiedName))
        {
            panel.Children.Add(new TextBlock { Text = info.QualifiedName, FontSize = 11, Opacity = 0.7 });
        }

        if (!string.IsNullOrWhiteSpace(info.Documentation))
        {
            panel.Children.Add(new TextBlock
            {
                Text = info.Documentation,
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
            });
        }

        if (!string.IsNullOrWhiteSpace(info.AssemblyName))
        {
            panel.Children.Add(new TextBlock { Text = info.AssemblyName, FontSize = 11, Opacity = 0.6 });
        }

        ToolTip.SetTip(_editor, panel);
        ToolTip.SetPlacement(_editor, placement);
        ToolTip.SetShowDelay(_editor, 0);
        ToolTip.SetIsOpen(_editor, true);
        _quickInfoOpen = true;
        _quickInfoOffset = info.Start;
    }

    private void CloseQuickInfo()
    {
        _hoverVersion++;
        if (!_quickInfoOpen)
        {
            return;
        }

        _quickInfoOpen = false;
        _quickInfoOffset = -1;
        ToolTip.SetIsOpen(_editor, false);
        ToolTip.SetTip(_editor, null);
    }

    private void OnReferencesRestored(object? sender, EventArgs e) => ScheduleDiagnostics();

    private static async Task PreloadReferencesAsync(ArcDocument document)
    {
        try
        {
            await document.RestoreNuGetAsync().ConfigureAwait(true);
        }
        catch (Exception)
        {
            // 还原失败在运行时会变成可见的错误块；语义层先按无引用处理。
        }
    }

    // ------------------------------------------------------------------ 输入与编辑

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Space && e.KeyModifiers == KeyModifiers.Control)
        {
            e.Handled = true;
            _ = ShowCompletionAsync(CompletionMode.Context);
            return;
        }

        if (e.Key == Key.F12 && e.KeyModifiers == KeyModifiers.None)
        {
            e.Handled = true;
            _ = GoToDefinitionAsync();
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

    private void ApplyEdits(IReadOnlyList<TextEdit> edits)
    {
        if (edits.Count == 0)
        {
            return;
        }

        var document = _editor.Document;
        document.UndoStack.StartUndoGroup();
        try
        {
            // 从后往前改：前面的偏移不会因为后面的插入/删除而失效。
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
    }

    private string WordAt(int offset)
    {
        var text = _editor.Text;
        var start = Math.Clamp(offset, 0, text.Length);
        while (start > 0 && IsIdentifierChar(text[start - 1]))
        {
            start--;
        }

        var end = Math.Clamp(offset, 0, text.Length);
        while (end < text.Length && IsIdentifierChar(text[end]))
        {
            end++;
        }

        return text[start..end];
    }

    private static bool IsIdentifierChar(char value) => char.IsLetterOrDigit(value) || value == '_';

    private static string? Loc(string key) => ArcLocalizationHub.Current?[key];

    /// <summary>补全项适配器：AvaloniaEdit 只认 <see cref="ICompletionData"/>，契约里的字段在这里换掉。</summary>
    private sealed class CompletionEntry(CompletionItem item) : ICompletionData
    {
        public IImage Image => null!;

        public string Text => item.DisplayText;

        public object Content => item.DisplayText;

        public object Description => item.Documentation ?? item.Detail ?? string.Empty;

        public double Priority => -item.Rank;

        public void Complete(TextArea textArea, ISegment completionSegment, EventArgs insertionRequestEventArgs)
        {
            textArea.Document.Replace(completionSegment, item.InsertText);
            var caret = item.CaretOffset >= 0
                ? completionSegment.Offset + item.CaretOffset
                : completionSegment.Offset + item.InsertText.Length;
            textArea.Caret.Offset = Math.Clamp(caret, 0, textArea.Document.TextLength);
        }
    }

    /// <summary>参数提示的数据源：窗口在构造时取一次当前值，所以每次刷新重建窗口而不是改属性。</summary>
    private sealed class SignatureProvider(SignatureHelp help) : IOverloadProvider
    {
        private int _selectedIndex = Math.Max(0, help.ActiveSignature);

        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;

        public int SelectedIndex
        {
            get => _selectedIndex;
            set
            {
                if (_selectedIndex == value)
                {
                    return;
                }

                _selectedIndex = value;
                PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(SelectedIndex)));
            }
        }

        public int Count => help.Signatures.Count;

        public string CurrentIndexText => $"{Math.Clamp(SelectedIndex, 0, Count - 1) + 1} / {Count}";

        public object CurrentHeader => help.Signatures[Math.Clamp(SelectedIndex, 0, Count - 1)].Signature;

        public object CurrentContent =>
            help.Signatures[Math.Clamp(SelectedIndex, 0, Count - 1)].Documentation ?? string.Empty;
    }
}
