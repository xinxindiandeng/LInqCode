using System.IO;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using LinqCode.Core.Results;
using LinqCode.Arc.Services.Results;
using LinqCode.Arc.Services.Output;

namespace LinqCode.Arc.Verification;

internal static partial class ShotRunner
{
    /// <summary>--shot 的共享状态：拆方法前它们是 Run 的局部变量，行为一字未改。</summary>
    private sealed partial class ShotSession
    {
        public void CaptureScroll()
        {
            // —— 结果滚动：页 / 末尾 / 开头三次，用偏移量证明真的动了 ——
            _documents.Select(_scroller);
            Dispatcher.UIThread.RunJobs();
            SelectOutputTab(_scroller, OutputTab.Results, _note);
            _window.SetResultsHeightForVerification(300);
            Dispatcher.UIThread.RunJobs();

            var scrollStart = _window.SelectedOutputScrollOffset();
            _window.ScrollResultsForVerification(ResultScrollAction.PageDown);
            Dispatcher.UIThread.RunJobs();
            var afterPage = _window.SelectedOutputScrollOffset();
            _window.ScrollResultsForVerification(ResultScrollAction.ToEnd);
            Dispatcher.UIThread.RunJobs();
            var afterEnd = _window.SelectedOutputScrollOffset();
            Capture(_window, _shell, Path.Combine(_directory, "arc-out-scroll.png"), dark: false, _note);
            _window.ScrollResultsForVerification(ResultScrollAction.ToStart);
            Dispatcher.UIThread.RunJobs();
            var afterHome = _window.SelectedOutputScrollOffset();

            _note($"result scroll: start={scrollStart.Y:0.#}, page={afterPage.Y:0.#}, "
                + $"end={afterEnd.Y:0.#}, home={afterHome.Y:0.#}");
            if (afterPage.Y <= scrollStart.Y || afterEnd.Y <= afterPage.Y || afterHome.Y != 0)
            {
                throw new InvalidOperationException(
                    $"结果滚动没有生效：start={scrollStart.Y:0.#}, page={afterPage.Y:0.#}, "
                    + $"end={afterEnd.Y:0.#}, home={afterHome.Y:0.#}");
            }

            // —— 键盘滚动：先证明结果区能拿到焦点，再真按一次 PageDown ——
            // 只断偏移量分不清「键没生效」和「焦点还在编辑器上」：后者按 PageDown 会把编辑器滚走、
            // 结果区一动不动，与「滚动功能没做」在同一张截图上完全一样。
            var focused = _window.FocusResultsForVerification();
            Dispatcher.UIThread.RunJobs();
            var keyboardStart = _window.SelectedOutputScrollOffset();
            _window.KeyPress(Key.PageDown, RawInputModifiers.None, PhysicalKey.PageDown, null);
            Dispatcher.UIThread.RunJobs();
            var afterKeyPage = _window.SelectedOutputScrollOffset();
            _window.KeyPress(Key.End, RawInputModifiers.None, PhysicalKey.End, null);
            Dispatcher.UIThread.RunJobs();
            var afterKeyEnd = _window.SelectedOutputScrollOffset();

            _note($"result focus: focused={focused}, holds={_window.ResultsFocusForVerification}, "
                + $"start={keyboardStart.Y:0.#}, pageDown={afterKeyPage.Y:0.#}, end={afterKeyEnd.Y:0.#}");
            if (!focused || !_window.ResultsFocusForVerification)
            {
                throw new InvalidOperationException("结果区拿不到键盘焦点：PageDown 会滚编辑器而不是结果。");
            }

            if (afterKeyPage.Y <= keyboardStart.Y || afterKeyEnd.Y <= afterKeyPage.Y)
            {
                throw new InvalidOperationException(
                    $"结果区的键盘滚动没生效：start={keyboardStart.Y:0.#}, "
                    + $"pageDown={afterKeyPage.Y:0.#}, end={afterKeyEnd.Y:0.#}");
            }

            _window.ScrollResultsForVerification(ResultScrollAction.ToStart);
            Dispatcher.UIThread.RunJobs();

            _window.SetResultsHeightForVerification(320);
            Dispatcher.UIThread.RunJobs();

            ClickTab(_window, _shell, _second, 1, _note);
            SelectOutputTab(_second, OutputTab.Sql, _note);
            Capture(_window, _shell, Path.Combine(_directory, "arc-out-sql.png"), dark: false, _note);
        }

        public void CaptureInspectionAndSyntax()
        {

            ClickTab(_window, _shell, _first, 0, _note);
            SelectOutputTab(_first, OutputTab.Inspection, _note);

            // 选中 C# 栏第一条代码行：一张图里同时能看到三栏同步高亮与标题行底色。
            var inspection = _first.Output.Inspection;
            var firstCodeIndex = 0;
            while (firstCodeIndex < inspection.CSharpLines.Count
                && !inspection.CSharpLines[firstCodeIndex].IsCode)
            {
                firstCodeIndex++;
            }

            if (firstCodeIndex < inspection.CSharpLines.Count)
            {
                inspection.SelectCSharp(firstCodeIndex);
            }

            Capture(_window, _shell, Path.Combine(_directory, "arc-out-inspection.png"), dark: false, _note);

            SelectOutputTab(_first, OutputTab.Syntax, _note);

            // 选中一行再拍：表格高亮、属性栏、路径栏、图上那个粗边框是同一份状态，
            // 一张图就能看出四方联动有没有断。
            var syntax = _first.Output.Syntax;
            if (syntax.Rows.Count > 1)
            {
                syntax.SelectRow(syntax.Rows[1].Index);
            }

            Capture(_window, _shell, Path.Combine(_directory, "arc-out-syntax.png"), dark: false, _note);
            _note($"syntax: boxes={_window.SelectedSyntaxGraphBoxes()}, nodes={syntax.GraphNodes.Count}"
                + $", rows={syntax.Rows.Count}, hint={syntax.Hint}"
                + $", properties={syntax.Detail.Properties.Count}, path={syntax.Detail.Path.Count}");

            // 关系图特写：391 行全展开时整棵树宽到 25% 也放不下，只看得到一片碎方框。
            // 折叠到顶层 + 切单栏，把图本身拍清楚。
            syntax.CollapseAll();
            _window.ShowSyntaxGraphOnly();
            if (syntax.Rows.Count > 1)
            {
                syntax.SelectRow(syntax.Rows[1].Index);
            }

            PumpFrames();
            Capture(_window, _shell, Path.Combine(_directory, "arc-out-graph.png"), dark: false, _note);
            _note($"graph: boxes={_window.SelectedSyntaxGraphBoxes()}, zoom={_window.SelectedSyntaxGraphZoom():P0}"
                + $", properties={syntax.Detail.Properties.Count}, path={syntax.Detail.Path.Count}");

            // 关系图是自绘的，配色走主题字典：深色下必须自己验一遍（白底黑字在这里最容易露馅）。
            Capture(_window, _shell, Path.Combine(_directory, "arc-out-graph-dark.png"), dark: true, _note);
        }
    }
}
