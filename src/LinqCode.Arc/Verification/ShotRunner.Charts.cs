using System.IO;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Threading;
using LinqCode.Core.Charts;
using LinqCode.Core.Results;
using LinqCode.Arc.Services.Results;
using LinqCode.Arc.Services.Output;

namespace LinqCode.Arc.Verification;

internal static partial class ShotRunner
{
    /// <summary>--shot 的共享状态：拆方法前它们是 Run 的局部变量，行为一字未改。</summary>
    private sealed partial class ShotSession
    {
        public void CaptureCharts()
        {
            // 图表页：三种图形同屏。控件是自绘的，画不出来时截图是空的 —— 所以先判块数，再看图。
            // 默认结果区 320px 只放得下一张图，验收时临时调高，之后恢复原高度。
            ClickTab(_window, _shell, _chart, 4, _note);
            SelectOutputTab(_chart, OutputTab.Results, _note);
            _window.SetResultsHeightForVerification(640);
            Dispatcher.UIThread.RunJobs();
            Capture(_window, _shell, Path.Combine(_directory, "arc-chart.png"), dark: false, _note);
            Capture(_window, _shell, Path.Combine(_directory, "arc-chart-dark.png"), dark: true, _note);
            var chartBlocks = _chart.Results.OfType<ChartResult>().ToList();
            _note($"chart blocks: {chartBlocks.Count}");
            if (chartBlocks.Count != 3)
            {
                throw new InvalidOperationException(
                    $"图表块数量不对（期望 3，实际 {chartBlocks.Count}）：Chart() 没有走到结果区。");
            }

            // —— 图表交互：点图例藏一条线 + 滚轮放大 ——
            // 只拍图不算数：「被藏起来的线」与「根本没画出来」在像素上完全一样，
            // 所以每一步都读回 Hidden/Zoom 两个数，再顺手拍一张给人看效果。
            var chartBefore = _window.ChartStateForVerification(1);
            var toggled = _window.ToggleChartLegendForVerification(1, 1);
            Dispatcher.UIThread.RunJobs();
            var chartToggled = _window.ChartStateForVerification(1);
            _note($"chart legend: toggled={toggled}, hidden {chartBefore.Hidden}->{chartToggled.Hidden}, "
                + $"zoom={chartToggled.Zoom:0.##}");
            if (!toggled || chartToggled.Hidden != chartBefore.Hidden + 1)
            {
                throw new InvalidOperationException(
                    $"点图例没有生效：toggled={toggled}, hidden {chartBefore.Hidden}->{chartToggled.Hidden}。");
            }

            Capture(_window, _shell, Path.Combine(_directory, "arc-chart-legend.png"), dark: false, _note);

            _window.ZoomChartForVerification(1, 4);
            Dispatcher.UIThread.RunJobs();
            var chartZoomed = _window.ChartStateForVerification(1);
            _note($"chart zoom: {chartToggled.Zoom:0.##} -> {chartZoomed.Zoom:0.##}");
            if (chartZoomed.Zoom <= chartToggled.Zoom + 0.01)
            {
                throw new InvalidOperationException(
                    $"滚轮缩放没有生效：{chartToggled.Zoom:0.##} -> {chartZoomed.Zoom:0.##}。");
            }

            Capture(_window, _shell, Path.Combine(_directory, "arc-chart-zoom.png"), dark: false, _note);

            _window.ResetChartForVerification(1);
            Dispatcher.UIThread.RunJobs();
            var chartReset = _window.ChartStateForVerification(1);
            _note($"chart reset: hidden={chartReset.Hidden}, zoom={chartReset.Zoom:0.##}");
            if (chartReset.Hidden != 0 || chartReset.Zoom > 1.001)
            {
                throw new InvalidOperationException(
                    $"图表复位没有生效：hidden={chartReset.Hidden}, zoom={chartReset.Zoom:0.##}。");
            }

            _window.SetResultsHeightForVerification(320);
            Dispatcher.UIThread.RunJobs();
        }

        public void CaptureChartDrillDown()
        {
            // —— 图表下钻：点数据点把分类带到编辑器 ——
            // 只拍图分不清「插进去了」与「点了没反应」：插入之后读回光标行，
            // 再撤销一步、读回同一行，证明这是一次可撤销的编辑而不是把整篇重写了一遍。
            var drill = _window.DrillChartPointForVerification(1, 0);
            _note($"chart drill: marker={drill.Marker}, text={drill.Text}, "
                + $"caretLine={drill.CaretLine}, line=\"{drill.Line}\"");
            if (string.IsNullOrEmpty(drill.Marker)
                || drill.Text.Length == 0
                || !drill.Line.Contains(drill.Text, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"点数据点没有把值带到编辑器：marker={drill.Marker}, text={drill.Text}, line=\"{drill.Line}\"。");
            }

            Capture(_window, _shell, Path.Combine(_directory, "arc-chart-drill.png"), dark: false, _note);

            _window.UndoEditorForVerification();
            Dispatcher.UIThread.RunJobs();
            var restoredLine = _window.CaretLineForVerification();
            _note($"chart drill undo: line=\"{restoredLine}\"");
            if (restoredLine.Contains(drill.Text, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"下钻插入撤销不回来（一次插入应是一步撤销）：line=\"{restoredLine}\"。");
            }

            // 饼图单独一张：三块图叠起来超过一屏，饼图会被裁在视口外。
            ClickTab(_window, _shell, _pie, 5, _note);
            SelectOutputTab(_pie, OutputTab.Results, _note);
            _window.SetResultsHeightForVerification(420);
            Dispatcher.UIThread.RunJobs();
            Capture(_window, _shell, Path.Combine(_directory, "arc-chart-pie.png"), dark: false, _note);
            _window.SetResultsHeightForVerification(320);
            Dispatcher.UIThread.RunJobs();
        }

        public void CaptureChartKinds()
        {
            // 面积 / 散点：结果区调高到 560 才放得下第二张图；悬浮提示单独再拍一张。
            ClickTab(_window, _shell, _kinds, 6, _note);
            SelectOutputTab(_kinds, OutputTab.Results, _note);
            _window.SetResultsHeightForVerification(560);
            Dispatcher.UIThread.RunJobs();
            Capture(_window, _shell, Path.Combine(_directory, "arc-chart-kinds.png"), dark: false, _note);
            var kindBlocks = _kinds.Results.OfType<ChartResult>().ToList();
            _note($"chart kinds: blocks={kindBlocks.Count}, kinds={string.Join(",", kindBlocks.Select(b => b.Spec.Kind))}");
            if (kindBlocks.Count != 2
                || kindBlocks[0].Spec.Kind != ChartKind.Area
                || kindBlocks[1].Spec.Kind != ChartKind.Scatter)
            {
                throw new InvalidOperationException(
                    $"面积/散点块不对：blocks={kindBlocks.Count}, kinds={string.Join(",", kindBlocks.Select(b => b.Spec.Kind))}");
            }

            // 悬浮提示：headless 没有真实指针，直接喂坐标（与 OnPointerMoved 同一条路径）。
            var hover = _window.HoverFirstChartMarkerForVerification();
            if (hover is not { } hovered || string.IsNullOrEmpty(hovered.Text))
            {
                throw new InvalidOperationException("图表悬浮提示没有命中任何数据点。");
            }

            Dispatcher.UIThread.RunJobs();
            Capture(_window, _shell, Path.Combine(_directory, "arc-chart-hover.png"), dark: false, _note);
            _note($"chart hover: text={hovered.Text}, at=({hovered.X:0.#},{hovered.Y:0.#})");

            _window.SetResultsHeightForVerification(320);
            Dispatcher.UIThread.RunJobs();
        }
    }
}
