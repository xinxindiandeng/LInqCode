using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Folding;
using ICSharpCode.AvalonEdit.Highlighting;
using ICSharpCode.AvalonEdit.Rendering;
using LinqCode.Abstractions.Ai;
using LinqCode.Abstractions.Semantic;
using LinqCode.Abstractions.Snippets;
using LinqCode.Core.Queries;
using LinqCode.Core.Text;
using TextSearch = LinqCode.Core.Text.TextSearch;
using LinqCode.UI.Dialogs;
using LinqCode.UI.Themes;

namespace LinqCode.UI.Editor;

public partial class CodeEditor
{
    private DocumentSnapshot Snapshot =>
        _snapshot ??= new DocumentSnapshot(
            (Document ?? QueryDocument.Parse(EditorBox.Text)).WithCode(EditorBox.Text),
            SnapshotOptions);

    private static void OnTextPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var editor = (CodeEditor)d;
        if (editor._updating)
        {
            return;
        }

        var text = e.NewValue as string ?? string.Empty;
        editor._updating = true;
        if (!string.Equals(editor.EditorBox.Text, text, StringComparison.Ordinal))
        {
            editor.EditorBox.Text = text;
        }

        editor._updating = false;
        editor._snapshot = null;
        editor.UpdatePlaceholder();
        editor.ScheduleFolding();
        editor.ScheduleDiagnostics();
    }

    private static void OnPlaceholderChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        ((CodeEditor)d).UpdatePlaceholder();

    private static void OnWordWrapChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var editor = (CodeEditor)d;
        var wrap = (bool)e.NewValue;
        editor.EditorBox.WordWrap = wrap;
        editor.EditorBox.HorizontalScrollBarVisibility = wrap
            ? ScrollBarVisibility.Disabled
            : ScrollBarVisibility.Auto;
    }

    private static void OnShowLineNumbersChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        ((CodeEditor)d).EditorBox.ShowLineNumbers = (bool)e.NewValue;

    /// <summary>
    /// 缩进宽度改动后要重排：AvaloniaEdit 只对「新输入」生效，
    /// 已有文本里制表符的显示宽度要等下一次布局才会按新值重算。
    /// </summary>
    private static void OnTabSizeChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var editor = (CodeEditor)d;

        // 0 或负数会让 AvaloniaEdit 抛参数异常，这里再兜一次（配置文件可以手改）。
        var size = Math.Clamp((int)e.NewValue, 1, 8);
        editor.EditorBox.Options.IndentationSize = size;
        editor._indentGuidesRenderer.TabSize = size;
        editor.EditorBox.TextArea.TextView.Redraw();
    }

    private static void OnUseSpacesChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        ((CodeEditor)d).EditorBox.Options.ConvertTabsToSpaces = (bool)e.NewValue;

    private static void OnHighlightCurrentLineChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        ((CodeEditor)d).EditorBox.Options.HighlightCurrentLine = (bool)e.NewValue;

    private static void OnShowWhitespaceChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var editor = (CodeEditor)d;
        var show = (bool)e.NewValue;
        editor.EditorBox.Options.ShowSpaces = show;
        editor.EditorBox.Options.ShowTabs = show;
    }

    private static void OnIndentGuidesChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var editor = (CodeEditor)d;
        editor._indentGuidesRenderer.IsEnabled = (bool)e.NewValue;
        editor._indentGuidesRenderer.TabSize = Math.Clamp(editor.TabSize, 1, 8);
    }

    private static void OnDocumentPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var editor = (CodeEditor)d;
        editor._snapshot = null;
        editor.ClearSpanHighlight();
        editor.ScheduleDiagnostics();
    }

    /// <summary>
    /// 编译选项变了（还原完成 / 换运行时 / 改头部引用）：缓存的快照作废，诊断重算。
    /// </summary>
    private static void OnSnapshotOptionsChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var editor = (CodeEditor)d;
        editor._snapshot = null;
        editor.ScheduleDiagnostics();
    }

    private static void OnSemanticServiceChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var editor = (CodeEditor)d;
        editor._snapshot = null;
        editor.ScheduleDiagnostics();
    }

    private static void OnBreakpointsChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var editor = (CodeEditor)d;
        if (e.OldValue is INotifyCollectionChanged oldCollection)
        {
            oldCollection.CollectionChanged -= editor.OnBreakpointsCollectionChanged;
        }

        if (e.NewValue is INotifyCollectionChanged newCollection && editor.IsLoaded)
        {
            // 未加载时不订阅：控件已卸载但 DataContext 仍指向旧页签时，
            // 集合事件会让页签一直持有编辑器，直到下次 Loaded/Unloaded 才释放。
            newCollection.CollectionChanged += editor.OnBreakpointsCollectionChanged;
        }

        editor.SyncBreakpoints();
    }

    private static void OnExecutionLineChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        ((CodeEditor)d).ApplyExecutionLine((int)e.NewValue);

    private static void OnNavigationLineChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var line = (int)e.NewValue;
        if (line > 0 && d is CodeEditor editor)
        {
            editor.GoToLine(line);
        }
    }

    private static void OnEditorFontSizeChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        ((CodeEditor)d).EditorBox.FontSize = (double)e.NewValue;

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _foldingManager ??= FoldingManager.Install(EditorBox.TextArea);
        UpdateFoldings();
        ThemeManager.ThemeChanged -= OnThemeChanged;
        ThemeManager.ThemeChanged += OnThemeChanged;
        ApplyTheme();
        if (Breakpoints is INotifyCollectionChanged breakpoints)
        {
            breakpoints.CollectionChanged -= OnBreakpointsCollectionChanged;
            breakpoints.CollectionChanged += OnBreakpointsCollectionChanged;
        }

        // VerifiedBreakpoints 在绑定发生时控件可能还没 Loaded（DP 回调里订阅被跳过），
        // Loaded 必须把两个集合都补订齐——否则调试器回填验证结果后边栏不刷新，
        // 已验证断点一直显示空心圈。
        if (VerifiedBreakpoints is INotifyCollectionChanged verified)
        {
            verified.CollectionChanged -= OnBreakpointsCollectionChanged;
            verified.CollectionChanged += OnBreakpointsCollectionChanged;
        }

        if (DisabledBreakpoints is INotifyCollectionChanged disabled)
        {
            disabled.CollectionChanged -= OnBreakpointsCollectionChanged;
            disabled.CollectionChanged += OnBreakpointsCollectionChanged;
        }

        SyncBreakpoints();
        ApplyExecutionLine(ExecutionLine);
        ScheduleDiagnostics();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        ThemeManager.ThemeChanged -= OnThemeChanged;
        if (Breakpoints is INotifyCollectionChanged breakpoints)
        {
            breakpoints.CollectionChanged -= OnBreakpointsCollectionChanged;
        }

        if (VerifiedBreakpoints is INotifyCollectionChanged verified)
        {
            verified.CollectionChanged -= OnBreakpointsCollectionChanged;
        }

        if (DisabledBreakpoints is INotifyCollectionChanged disabled)
        {
            disabled.CollectionChanged -= OnBreakpointsCollectionChanged;
        }

        _foldingTimer.Stop();
        _hoverTimer.Stop();
        _diagnosticsCts?.Cancel();
        _quickInfo.Shutdown();
        HideAiCompletion();
        _completionTimer.Stop();
        _completion.Shutdown();
        _parameterTimer.Stop();
        _parameterHint.Shutdown();
    }

    private void OnThemeChanged(object? sender, EventArgs e)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(ApplyTheme);
            return;
        }

        ApplyTheme();
    }

    private void ApplyTheme()
    {
        if (TryFindResource("SelectionBrush") is Brush selection)
        {
            EditorBox.TextArea.SelectionBrush = selection;
        }

        if (TryFindResource("ForegroundBrush") is Brush caret)
        {
            EditorBox.TextArea.Caret.CaretBrush = caret;
        }

        if (TryFindResource("LineNumberBrush") is Brush lineNumber)
        {
            EditorBox.LineNumbersForeground = lineNumber;
        }

        // 着色器改的是颜色对象本身，已经生成的文字行不会自己重画，必须整块重绘。
        SyntaxHighlightingTheme.Apply(_highlighting, this);

        _markerService.Redraw();
        _spanHighlight.Invalidate();
        EditorBox.TextArea.TextView.Redraw();
    }

    private void UpdatePlaceholder() =>
        PlaceholderText.Visibility = string.IsNullOrEmpty(EditorBox.Text) ? Visibility.Visible : Visibility.Collapsed;

}
