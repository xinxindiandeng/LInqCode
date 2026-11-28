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
    /// <summary>
    /// 查找条占一行布局，显示/隐藏会改变编辑器的可用高度。
    /// AvaloniaEdit 的 TextView 不会因为父容器行高变化自动重算可视行，必须显式作废——
    /// 否则会出现"编辑器整块空白、只有高亮块浮在上面"这种只在截图上才发现的画面。
    /// </summary>
    private void InvalidateEditorLayout()
    {
        EditorBox.InvalidateMeasure();
        EditorBox.TextArea.TextView.InvalidateMeasure();
        EditorBox.TextArea.TextView.InvalidateVisual();
        Dispatcher.UIThread.Post(
            () =>
            {
                EditorBox.TextArea.TextView.InvalidateVisual();
                EditorBox.TextArea.Caret.BringCaretToView();
            },
            DispatcherPriority.Loaded);
    }

    /// <summary>截图/验收用：按替换模式打开查找条并填词，返回命中数。</summary>
    internal int SeedFindForVerification(string query, string replacement)
    {
        OpenReplace();
        FindBox.Text = query;
        ReplaceBox.Text = replacement;
        RefreshSearch(selectCurrent: true);

        // 查找条是新增的一行布局：headless 下没有渲染循环自动推动，
        // 这里手动把布局与重绘泵完，否则截到的是"编辑器内容还没重排"的那一帧。
        for (var i = 0; i < 10; i++)
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(15);
        }

        return _matches.Count;
    }

    /// <summary>
    /// 截图验收用的编辑器布局快照。留着不是为了「看数」：<c>--shot</c> 拿它判一条
    /// 「可见且有文本时必须排得出可视行」。判据抓的是行定义错位把编辑器行压成几像素、
    /// 界面全白却一路不报错那类故障（2026-11-19 真实事故：六行布局插行后下标没跟着改）。
    /// </summary>
    internal string DescribeEditorLayout() =>
        $"lines={LineCount}, text={EditorBox.Text.Length}, editor={EditorBox.Bounds.Width}x{EditorBox.Bounds.Height}, "
        + $"visible={EditorBox.IsVisible}, view={EditorBox.TextArea.TextView.Bounds.Width}x{EditorBox.TextArea.TextView.Bounds.Height}, "
        + $"visualLines={EditorBox.TextArea.TextView.VisualLines.Count}, "
        + $"rowCount={RootGrid.RowDefinitions.Count}, rows=[" + string.Join(",", RootGrid.RowDefinitions.Select(
            r => $"{(r.Height.IsStar ? "star" : r.Height.IsAuto ? "auto" : r.Height.Value.ToString("F0"))}:{r.ActualHeight:F0}")) + "], "
        + $"grid={RootGrid.Bounds.Width}x{RootGrid.Bounds.Height}, "
        + $"editorRow={Grid.GetRow(EditorBox)}, barRow={Grid.GetRow(FindBar)}";

    /// <summary>编辑器可见、也有文本，却一行都排不出来 —— 布局被压塌了（不是空文档）。</summary>
    internal bool EditorViewportCollapsed =>
        EditorBox.IsVisible
        && EditorBox.Text.Length > 0
        && EditorBox.TextArea.TextView.VisualLines.Count == 0;

    /// <summary>真正喂给 AvaloniaEdit 的缩进设置；截图脚本用它判「设置到底有没有下发」。</summary>
    internal (int TabSize, bool UseSpaces) IndentOptions =>
        (EditorBox.Options.IndentationSize, EditorBox.Options.ConvertTabsToSpaces);

    /// <summary>截图/验收用：关闭查找条，恢复原布局。</summary>
    internal void CloseFindForVerification() => CloseFind();

    /// <summary>
    /// 截图/验收用：临时改结果区行高（见 <c>MainWindow.SetResultsHeightForVerification</c>）。
    /// </summary>
    internal void SetResultsHeightForVerification(double height)
    {
        if (height <= 0)
        {
            return;
        }

        _resultsHeight = new GridLength(height);
        RootGrid.RowDefinitions[SplitterRow].Height = new GridLength(5);
        RootGrid.RowDefinitions[ResultsRow].Height = _resultsHeight;
        InvalidateEditorLayout();
    }

}
