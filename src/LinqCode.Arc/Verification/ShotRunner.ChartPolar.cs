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
        public void CaptureChartPolarAndDual()
        {
            // 雷达 / 漏斗：两种新图形同屏。结果区 600 才放得下两张 260px 的图 + 块标题。
            ClickTab(_window, _shell, _radarFunnel, 7, _note);
            SelectOutputTab(_radarFunnel, OutputTab.Results, _note);
            _window.SetResultsHeightForVerification(600);
            Dispatcher.UIThread.RunJobs();
            Capture(_window, _shell, Path.Combine(_directory, "arc-chart-radar-funnel.png"), dark: false, _note);
            // 同屏那张只放得下两张图的上半截（结果区 600、窗口更矮），漏斗的图例在卡片底部看不到。
            // 所以再滚到底拍一张：这张才是「图例落在卡片内、没压住最后一段」的证据。
            _window.ScrollResultsForVerification(ResultScrollAction.ToEnd);
            Dispatcher.UIThread.RunJobs();
            Capture(_window, _shell, Path.Combine(_directory, "arc-chart-funnel.png"), dark: false, _note);
            _window.ScrollResultsForVerification(ResultScrollAction.ToStart);
            Dispatcher.UIThread.RunJobs();

            var polarBlocks = _radarFunnel.Results.OfType<ChartResult>().ToList();
            _note($"chart polar: blocks={polarBlocks.Count}, "
                + $"kinds={string.Join(",", polarBlocks.Select(b => b.Spec.Kind))}");
            if (polarBlocks.Count != 2
                || polarBlocks[0].Spec.Kind != ChartKind.Radar
                || polarBlocks[1].Spec.Kind != ChartKind.Funnel)
            {
                throw new InvalidOperationException(
                    $"雷达/漏斗块不对：blocks={polarBlocks.Count}, "
                    + $"kinds={string.Join(",", polarBlocks.Select(b => b.Spec.Kind))}");
            }

            // 雷达图的顶点也要能悬浮：marker 建了但半径算成 0 时图看着是对的、提示永远不出现。
            var polarHover = _window.HoverFirstChartMarkerForVerification();
            if (polarHover is not { } polarHovered || string.IsNullOrEmpty(polarHovered.Text))
            {
                throw new InvalidOperationException("雷达图的顶点没有命中任何数据点。");
            }

            _note($"chart radar hover: text={polarHovered.Text}, at=({polarHovered.X:0.#},{polarHovered.Y:0.#})");
            _window.SetResultsHeightForVerification(320);
            Dispatcher.UIThread.RunJobs();

            // 双轴：只选不点标签 —— 第 10 个标签在溢出区里，点坐标会落到横向滚动条上。
            // 「点标签能切换」已由前面几个标签验过，这里要验的是右轴刻度画出来了。
            _documents.Select(_dualAxis);
            Dispatcher.UIThread.RunJobs();
            SelectOutputTab(_dualAxis, OutputTab.Results, _note);
            _window.SetResultsHeightForVerification(360);
            Dispatcher.UIThread.RunJobs();
            Capture(_window, _shell, Path.Combine(_directory, "arc-chart-dual-axis.png"), dark: false, _note);
            var dualBlocks = _dualAxis.Results.OfType<ChartResult>().ToList();
            var secondarySeries = dualBlocks.Count == 1
                ? dualBlocks[0].Spec.Series.Count(series => series.OnSecondaryAxis)
                : 0;
            _note($"chart dual: blocks={dualBlocks.Count}, secondarySeries={secondarySeries}");
            if (dualBlocks.Count != 1
                || dualBlocks[0].Spec.Kind != ChartKind.Line
                || secondarySeries != 1)
            {
                throw new InvalidOperationException(
                    $"双轴图不对：blocks={dualBlocks.Count}, secondarySeries={secondarySeries}。");
            }

            // 次轴的点也要能悬浮：右轴刻度算错时图看着正常，但提示会落到别处。
            // 用「第一个次轴点」而不是「第一个点」：双轴图里第一个点永远是主轴那条，验了等于没验。
            var dualHover = _window.HoverSecondaryChartMarkerForVerification();
            if (dualHover is not { } dualHovered)
            {
                throw new InvalidOperationException("双轴图没有命中任何次轴数据点。");
            }

            if (string.IsNullOrEmpty(dualHovered.Text)
                || !dualHovered.Text.Contains(ChartSvg.SecondarySuffix, StringComparison.Ordinal))
            {
                throw new InvalidOperationException($"双轴图的次轴提示没有标出右轴：{dualHovered.Text}。");
            }

            _note($"chart dual hover: text={dualHovered.Text}, at=({dualHovered.X:0.#},{dualHovered.Y:0.#})");
        }

        public void ExportCharts()
        {
            // —— 导出 SVG：跳过文件对话框（离屏点不了系统对话框），验「取图 → 内核写盘」这条链 ——
            var exportPath = Path.Combine(_directory, "chart-export.svg");
            if (File.Exists(exportPath))
            {
                File.Delete(exportPath);
            }

            var exported = _window.ExportChartsForVerification(exportPath);
            if (exported.Count != 1 || !File.Exists(exportPath))
            {
                throw new InvalidOperationException($"图表导出没有写出文件：{exported.Count} 个。");
            }

            var exportedText = File.ReadAllText(exportPath);
            if (!exportedText.StartsWith("<?xml", StringComparison.Ordinal)
                || !exportedText.Contains("<svg", StringComparison.Ordinal)
                || !exportedText.Contains("<title>", StringComparison.Ordinal))
            {
                throw new InvalidOperationException("导出的 SVG 不是完整文档（缺 XML 声明 / <svg> / 标题）。");
            }

            _note($"chart export: {exported.Count} file(s), {new FileInfo(exportPath).Length} bytes -> {exportPath}");

            // —— 导出 PNG：同一条链的位图分支。SVG 能开不代表 PNG 画得出来，
            //    这里解 PNG 头拿宽高，再断「不是一张全白的空位图」——
            //    光栅化没跑、布局尺寸传 0 都会产出一个能打开但空白的文件。——
            var pngPath = Path.Combine(_directory, "chart-export.png");
            if (File.Exists(pngPath))
            {
                File.Delete(pngPath);
            }

            var exportedPng = _window.ExportChartsForVerification(pngPath, ChartExportFormat.Png);
            if (exportedPng.Count != 1 || !File.Exists(pngPath))
            {
                throw new InvalidOperationException($"图表 PNG 导出没有写出文件：{exportedPng.Count} 个。");
            }

            var (pngWidth, pngHeight) = ReadPngSize(pngPath);
            if (pngWidth != ChartExport.DefaultWidth || pngHeight != ChartExport.DefaultHeight)
            {
                throw new InvalidOperationException($"导出的 PNG 尺寸不对：{pngWidth}x{pngHeight}。");
            }

            if (new FileInfo(pngPath).Length < 2048)
            {
                throw new InvalidOperationException($"导出的 PNG 只有 {new FileInfo(pngPath).Length} 字节，几乎肯定是空图。");
            }

            _note($"chart export png: {new FileInfo(pngPath).Length} bytes, {pngWidth}x{pngHeight} -> {pngPath}");
        }
    }
}
