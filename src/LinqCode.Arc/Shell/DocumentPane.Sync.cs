using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using AvaloniaEdit;
using AvaloniaEdit.Document;
using AvaloniaEdit.Editing;
using AvaloniaEdit.Folding;
using AvaloniaEdit.Rendering;
using LinqCode.Abstractions.Ai;
using LinqCode.Abstractions.Semantic;
using LinqCode.Abstractions.Snippets;
using LinqCode.Arc.Dialogs;
using LinqCode.Arc.Editor;
using LinqCode.Arc.Localization;
using LinqCode.Arc.Services.Documents;
using LinqCode.Core.Layout;
using LinqCode.Localization;

namespace LinqCode.Arc.Shell;

public partial class DocumentPane
{
    private void OnEditorTextChanged(object? sender, EventArgs e)
    {
        // 文本一变，旧建议的位置与内容都可能失效：直接丢弃。
        HideAiCompletion();
        // 折叠区间跟文本走：放在回环保护之前，外部改写文本也能触发重算。
        ScheduleFolding();

        if (_syncingText || _document is null)
        {
            return;
        }

        _syncingText = true;
        try
        {
            _document.Code = EditorBox.Text;
        }
        finally
        {
            _syncingText = false;
        }

        _semantics?.OnTextChanged();

        // 普通编辑（不是多光标批量编辑）之后偏移全失效：多选区直接收掉。
        if (!_applyingMulti && _multi.Ranges.Count > 0)
        {
            _multi.Clear();
            RefreshMultiHighlights();
        }

        // 文本变短后越界书签不再有行可画；顺手收缩一次，避免边栏残留幽灵标记。
        if (!_bookmarks.IsEmpty)
        {
            RefreshBookmarkMargin();
        }

        // 内容变了，命中位置必然要重算；排到输入之后再做，避免在文档变更里改渲染集合。
        if (FindBar.IsVisible)
        {
            Dispatcher.UIThread.Post(() => RefreshSearch(selectCurrent: false), DispatcherPriority.Background);
        }
    }

    private void OnDocumentPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ArcDocument.Code) or null)
        {
            SyncTextFromDocument();
            // 外部改 Code（安装 NuGet 引用会重写头部）时，编辑器文本已悄悄换掉，
            // TextChanged 被回环保护吞掉，所以这里补一次语义刷新。
            _semantics?.OnTextChanged();
            return;
        }

        if (e.PropertyName == nameof(ArcDocument.ExecutionLine))
        {
            var line = _document?.ExecutionLine ?? 0;
            _executionRenderer?.SetLine(line);
            if (line > 0)
            {
                EditorBox.ScrollToLine(Math.Clamp(line, 1, Math.Max(1, LineCount)));
            }

            return;
        }

        if (e.PropertyName == nameof(ArcDocument.NavigationLine) && _document is { NavigationLine: > 0 } document)
        {
            GoToLine(document.NavigationLine);
            return;
        }

        // 分屏 / 全屏都是「行列重排」，统一交给显隐那一个出口：它会顺带处理
        // 结果区被隐藏时不该分屏、全屏压平工具栏这些耦合条件。
        // SecondaryOutput 也在这里刷新：文档侧已保证建完才发 ResultsLayout，这条是兜底。
        if (e.PropertyName is nameof(ArcDocument.ResultsLayout)
            or nameof(ArcDocument.IsResultsFullScreen)
            or nameof(ArcDocument.SecondaryOutput))
        {
            ApplyResultsVisibility();
        }
    }

    private void OnSettingsPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ArcShellSettings.IsResultsVisible) or null)
        {
            ApplyResultsVisibility();
        }

        // 缩进宽度不是可绑定属性（在 TextEditorOptions 上），只能显式下发。
        if (e.PropertyName is nameof(ArcShellSettings.TabSize)
            or nameof(ArcShellSettings.UseSpaces)
            or null)
        {
            ApplyIndentOptions();
        }

        // 其余编辑器细粒度开关同样在 TextEditorOptions 上，走同一个显式下发入口。
        if (e.PropertyName is nameof(ArcShellSettings.HighlightCurrentLine)
            or nameof(ArcShellSettings.ShowWhitespace)
            or nameof(ArcShellSettings.IndentGuides)
            or null)
        {
            ApplyEditorOptions();
        }
    }

    /// <summary>把当前行高亮 / 空白字符 / 缩进参考线灌进 AvaloniaEdit。</summary>
    private void ApplyEditorOptions()
    {
        var highlight = _settings?.HighlightCurrentLine ?? true;
        var whitespace = _settings?.ShowWhitespace ?? false;
        var guides = _settings?.IndentGuides ?? false;

        EditorBox.Options.HighlightCurrentLine = highlight;
        EditorBox.Options.ShowSpaces = whitespace;
        EditorBox.Options.ShowTabs = whitespace;

        if (_indentGuideRenderer is not null)
        {
            _indentGuideRenderer.TabSize = _settings?.TabSize ?? 4;
            _indentGuideRenderer.IsEnabled = guides;
        }
    }

    /// <summary>
    /// 把壳层里的缩进偏好灌进 AvaloniaEdit：宽度只影响之后输入的缩进，
    /// 已有文本里的制表符要等重绘才按新宽度显示，所以这里主动 Redraw 一次。
    /// </summary>
    private void ApplyIndentOptions()
    {
        var size = _settings?.TabSize ?? 4;
        var spaces = _settings?.UseSpaces ?? true;

        if (EditorBox.Options.IndentationSize == size
            && EditorBox.Options.ConvertTabsToSpaces == spaces)
        {
            return;
        }

        EditorBox.Options.IndentationSize = size;
        EditorBox.Options.ConvertTabsToSpaces = spaces;
        if (_indentGuideRenderer is not null)
        {
            _indentGuideRenderer.TabSize = size;
        }

        EditorBox.TextArea.TextView.Redraw();
    }

}
