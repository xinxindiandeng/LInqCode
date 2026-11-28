using System.Diagnostics;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using LinqCode.Arc.Services.Documents;
using LinqCode.Arc.Services.Explorer;
using LinqCode.Core.Results;
using LinqCode.Arc.Services.Results;
using LinqCode.Arc.Services.Output;
using LinqCode.Arc.Shell;

namespace LinqCode.Arc.Verification;

internal static partial class ShotRunner
{

    /// <summary>
    /// 点一下指定标签，断言选中项真的换了。
    /// </summary>
    /// <remarks>
    /// 坐标从窗口的 <see cref="MainWindow.GetTabCenter"/> 取，不写死像素：
    /// 这一版的标签条被挪到了「资源管理器右侧 + 标题栏下方」，任何一次布局调整都会让旧坐标失效。
    /// 点完把指针挪到空白处：留在标签上会弹标题提示气泡，截图里就是一块盖住编辑器的浮层，
    /// 拿去做像素比对会被误判成「界面变了」。
    /// </remarks>
    private static void ClickTab(
        MainWindow window,
        ShellViewModel shell,
        ArcDocument expected,
        int index,
        Action<string> note)
    {
        var point = window.GetTabCenter(index)
            ?? throw new InvalidOperationException($"第 {index} 个标签还没完成布局，拿不到坐标。");

        window.MouseDown(point, MouseButton.Left, RawInputModifiers.None);
        window.MouseUp(point, MouseButton.Left, RawInputModifiers.None);
        window.MouseMove(new Point(680, 420), RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();

        note($"click at {point}: selected={shell.Documents.SelectedDocument?.Title}, expected={expected.Title}");
        if (!ReferenceEquals(shell.Documents.SelectedDocument, expected))
        {
            throw new InvalidOperationException(
                $"点击标签没有切换选中项（当前是 {shell.Documents.SelectedDocument?.Title ?? "(无)"}）。");
        }
    }


    /// <summary>「客户」那一格（第 1 行的那一列）的文字：折没折只看这一格。</summary>
    /// <remarks>按表头找列，不按下标写死：列顺序一改，按下标取到的是「序号」，永远看不出折叠。</remarks>
    private static string NestedCell(ArcDocument document)
    {
        var grid = document.Results.OfType<GridResult>().FirstOrDefault();
        if (grid is null || grid.Rows.Count == 0)
        {
            return string.Empty;
        }

        var index = grid.Columns
            .Select((column, position) => (column.Header, position))
            .Where(pair => string.Equals(pair.Header, "客户", StringComparison.Ordinal))
            .Select(pair => pair.position)
            .DefaultIfEmpty(-1)
            .First();

        return index >= 0 && index < grid.Rows[0].Cells.Count
            ? grid.Rows[0].Cells[index].Text
            : string.Empty;
    }


    /// <summary>改折叠层级并等重排落地：解析在后台线程，成品回界面线程整体替换。</summary>
    /// <remarks>
    /// 不能直接 <c>GetResult()</c>：续体要回到被堵住的界面线程，会死锁。
    /// 与页签切换同一套泵法（<c>RunJobs</c> + 短睡），最后再把异常抛出来。
    /// </remarks>
    private static void ApplyNesting(ArcDocument document, int level)
    {
        var task = document.SetResultsNestingLevelAsync(level);
        var stopwatch = Stopwatch.StartNew();
        while (!task.IsCompleted && stopwatch.ElapsedMilliseconds < 8000)
        {
            Thread.Sleep(15);
            Dispatcher.UIThread.RunJobs();
        }

        Dispatcher.UIThread.RunJobs();
        task.GetAwaiter().GetResult();
    }


    /// <summary>
    /// 切输出区页签并等它把内容准备好。
    /// </summary>
    /// <remarks>
    /// 页签命令是 fire-and-forget（界面点击不能 await），内部会 <c>await Task.Run(...)</c> 再回到界面线程。
    /// 这里循环 <see cref="Dispatcher.UIThread.RunJobs"/> 把续体泵出来——既不死锁，也真的等到内容就绪，
    /// 否则截图拍到的会是「正在反编译…」那一帧。
    /// </remarks>
    private static void SelectOutputTab(ArcDocument document, OutputTab tab, Action<string> note)
    {
        var item = document.Output.Tabs.First(candidate => candidate.Tab == tab);
        item.SelectCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();

        var stopwatch = Stopwatch.StartNew();
        while (stopwatch.ElapsedMilliseconds < 8000)
        {
            if (IsTabReady(document.Output, tab))
            {
                note($"tab {tab} ready in {stopwatch.ElapsedMilliseconds} ms");
                return;
            }

            Thread.Sleep(15);
            Dispatcher.UIThread.RunJobs();
        }

        note($"tab {tab} 超时（8s），按当前状态截图");
    }


    private static bool IsTabReady(OutputPanelModel output, OutputTab tab) => tab switch
    {
        OutputTab.Expression => output.HasExpressionText || output.ExpressionHint.Length > 0,
        OutputTab.Sql => output.HasSqlText || output.SqlHint.Length > 0,
        OutputTab.Inspection => !output.Inspection.IsLoading
            && (output.Inspection.Methods.Count > 0 || output.Inspection.EmptyHint.Length > 0),
        OutputTab.Syntax => output.Syntax.Rows.Count > 0 || output.Syntax.Hint.Length > 0,
        _ => true,
    };


    private static ArcSampleNode? FirstSampleFile(IEnumerable<ArcSampleNode> nodes)
    {
        foreach (var node in nodes)
        {
            if (node.Sample is not null)
            {
                return node;
            }

            if (FirstSampleFile(node.Children) is { } nested)
            {
                return nested;
            }
        }

        return null;
    }
}
