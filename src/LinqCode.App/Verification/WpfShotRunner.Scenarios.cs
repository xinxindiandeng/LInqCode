using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using LinqCode.UI.Shell;

namespace LinqCode.App.Verification;

internal static partial class WpfShotRunner
{
    private sealed partial class ShotSession
    {
    /// <summary>一种要验收的结果形态。</summary>
    /// <param name="Name">产物文件名里的标识。</param>
    /// <param name="SourceFile">仓库内现成脚本（相对当前目录）；为 <see langword="null"/> 时用 <paramref name="Script"/>。</param>
    /// <param name="Script">脚本正文（不含 <c>&lt;Query&gt;</c> 头，写盘时补）。</param>
    /// <param name="Needle">结果里必须出现的字符串 —— 「界面拿到的是这次查询的结果」的证据。</param>
    private sealed record Scenario(string Name, string? SourceFile, string? Script, string Needle);

    /// <summary>
    /// 三个结果形态：对象表格、纯文本、异常。
    /// </summary>
    /// <remarks>
    /// 【为什么只挑这三种】它们覆盖结果区的三条主路径：对象图 HTML / 文本块 / 错误块。
    /// 图表与交互控件走 WebView2 渲染，在无 GPU 的自动化会话里浏览器进程必崩（实测），
    /// 截出来只会是降级文本，不构成「图表画对了」的证据 —— 那部分由 Arc 的
    /// <c>--shot</c>（Skia 自绘）与 CLI 的图表导出负责，WPF 侧不重复验。
    /// </remarks>
    private static readonly Scenario[] Scenarios =
    [
        new("linq", Path.Combine("samples", "01-linq-basics.linq"), null, "Grace"),
        new("text", null, "\"hello from wpf\".Dump();", "hello from wpf"),
        new("error", null, "var x = 1;\nthrow new InvalidOperationException(\"boom \" + x);", "boom 1"),
    ];

    public async Task RunScenariosAsync()
    {
        var window = _composition.Window;
        await WaitUntilAsync(() => window.IsLoaded, "窗口完成加载").ConfigureAwait(true);
        _note("window loaded");

        foreach (var scenario in Scenarios)
        {
            await RunOneAsync(scenario).ConfigureAwait(true);
        }

        // 整窗截图放在最后：此时窗口里是最后一个场景的真实结果，而不是空文档。
        var root = (FrameworkElement)window.Content;
        RenderTo(root, Path.Combine(_directory, "main.png"), WindowWidth, WindowHeight);
        _note("captured main.png");
    }

    private async Task RunOneAsync(Scenario scenario)
    {
        var viewModel = _composition.ViewModel;
        var path = scenario.SourceFile is { } relative
            ? Path.Combine(Environment.CurrentDirectory, relative)
            : WriteScript(scenario);

        _note($"[{scenario.Name}] open: {path}");
        viewModel.OpenFile(path);
        await WaitUntilAsync(() => viewModel.SelectedTab is not null, "打开脚本").ConfigureAwait(true);

        var tab = viewModel.SelectedTab!;
        viewModel.RunCommand.Execute(null);
        await WaitForQueryAsync(viewModel, tab, scenario.Name).ConfigureAwait(true);
        _note($"[{scenario.Name}] chunks={tab.Chunks.Count}, status={tab.StatusText}");

        await CaptureScenarioAsync(scenario, tab).ConfigureAwait(true);
    }

    /// <summary>把脚本写到输出目录下的 scripts/，带 <c>&lt;Query&gt;</c> 头按语句模式运行。</summary>
    private string WriteScript(Scenario scenario)
    {
        var directory = Path.Combine(_directory, "scripts");
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, scenario.Name + ".linq");
        File.WriteAllText(
            path,
            "<Query Kind=\"Statements\">\n  <Name>" + scenario.Name + "</Name>\n</Query>\n\n" + scenario.Script + "\n",
            new UTF8Encoding(false));
        return path;
    }

    /// <summary>等查询收尾，并把中间状态打进日志（卡住时能看出卡在哪个条件）。</summary>
    private async Task WaitForQueryAsync(MainViewModel viewModel, QueryTabViewModel tab, string name)
    {
        var stopwatch = Stopwatch.StartNew();
        var lastTick = -1;
        while (true)
        {
            if (!viewModel.IsRunning && tab.HasResults)
            {
                return;
            }

            var seconds = (int)(stopwatch.ElapsedMilliseconds / 1000);
            if (seconds / 2 > lastTick)
            {
                lastTick = seconds / 2;
                _note($"[{name}] tick {seconds}s: running={viewModel.IsRunning}, tabRunning={tab.IsRunning}, " +
                      $"chunks={tab.Chunks.Count}, status={tab.StatusText}");
            }

            if (stopwatch.ElapsedMilliseconds > 60000)
            {
                throw new TimeoutException(
                    $"[{name}] 60 s 内没有完成（running={viewModel.IsRunning}, has={tab.HasResults}, chunks={tab.Chunks.Count}）。");
            }

            await Task.Delay(50).ConfigureAwait(true);
        }
    }

    /// <summary>轮询等待。用 <see cref="Task.Delay"/> 而不是同步堵，续体才能回到 UI 线程。</summary>
    private static async Task WaitUntilAsync(Func<bool> condition, string what, int timeoutMs = 20000)
    {
        var stopwatch = Stopwatch.StartNew();
        while (!condition())
        {
            if (stopwatch.ElapsedMilliseconds > timeoutMs)
            {
                throw new TimeoutException($"{what}：{timeoutMs} ms 内没有完成。");
            }

            await Task.Delay(25).ConfigureAwait(true);
        }
    }
    }
}
