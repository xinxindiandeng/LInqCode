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

/// <summary>
/// 把 Roslyn 语义能力接到 AvaloniaEdit 上：补全、诊断、快速信息、转到定义、重命名、格式化、参数提示。
/// </summary>
/// <remarks>
/// 全部走 <see cref="ISemanticService"/>，这里只负责「什么时候问、结果画在哪」；
/// 消抖与请求代次用整数版本号，不用 CancellationTokenSource——省掉一组需要释放的字段。
/// 语言服务抛异常一律吞掉：输入不能因为补全失败而中断。
/// </remarks>
public sealed partial class SemanticEditor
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

    private static string? Loc(string key) => ArcLocalizationHub.Current?[key];
}
