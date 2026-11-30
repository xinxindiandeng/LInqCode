using System.Windows;
using System.Windows.Media;
using LinqCode.UI.Editor;
using LinqCode.UI.Localization;

namespace LinqCode.UI.Shell;

// 编辑器侧事件转发 + 可视树查找：编辑器在 TabControl 的 ContentTemplate 里拿不到字段引用，只能按当前页签找。
public partial class MainWindow
{

    private void OnCaretPositionChanged(object? sender, CaretPosition position)
    {
        if (DataContext is MainViewModel viewModel)
        {
            viewModel.UpdateCaret(position);
        }
    }

    private void OnSyntaxSpanSelected(object? sender, Results.SyntaxSpanSelection selection)
    {
        var editor = FindActiveEditor();
        if (editor is null)
        {
            return;
        }

        if (selection.IsEmpty)
        {
            editor.ClearSpanHighlight();
            return;
        }

        editor.HighlightSpan(selection.Start, selection.Length);
    }

    /// <summary>
    /// 图表下钻：把点中的数据点带到编辑器（分类 → 字符串字面量；Ctrl+点击 → 数值）。
    /// </summary>
    /// <remarks>
    /// 结果页只回传「点中了哪个点」，插到哪儿由这里决定 —— 必须是当前页签的编辑器。
    /// 分屏时两个 <see cref="Results.ResultsView"/> 都会发这个事件，写法一样。
    /// 状态栏写一句与悬浮提示同源的描述，用来证明带走的正是鼠标指着的那个点。
    /// </remarks>
    private void OnChartDrillDownRequested(object? sender, Results.ChartDrillDownRequest request)
    {
        if (FindActiveEditor() is not { } editor || !editor.InsertTextAtCaret(request.Text))
        {
            return;
        }

        if (DataContext is MainViewModel viewModel)
        {
            viewModel.StatusText = LocalizationHub.Current?.Format("Chart.DrillDown", request.Description)
                ?? $"Inserted {request.Description} into the editor";
        }
    }

    private async void OnAiPromptRequested(object? sender, string prompt)
    {
        if (DataContext is not MainViewModel viewModel)
        {
            return;
        }

        try
        {
            await viewModel.OpenAiAssistantAsync(string.IsNullOrWhiteSpace(prompt) ? null : prompt);
        }
        catch (Exception)
        {
            // command 路径同一入口；这里兜住异步事件里的异常，避免落到 Dispatcher 未处理。
        }
    }

    /// <summary>
    /// 编辑器在 TabControl 的 ContentTemplate 里（每个页签各自一份），拿不到字段引用，
    /// 只能从当前选中页签的可视树里找——未选中的页签内容不参与布局，树里只有一份，不会找错。
    /// </summary>
    internal Editor.CodeEditor? FindActiveEditor() => FindDescendant<Editor.CodeEditor>(DocumentTabs);

    private static T? FindDescendant<T>(DependencyObject? root)
        where T : DependencyObject
    {
        if (root is null)
        {
            return null;
        }

        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var index = 0; index < count; index++)
        {
            var child = VisualTreeHelper.GetChild(root, index);
            if (child is T match)
            {
                return match;
            }

            if (FindDescendant<T>(child) is { } nested)
            {
                return nested;
            }
        }

        return null;
    }
}