using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using LinqCode.UI.Results;

namespace LinqCode.App.Verification;

internal static partial class WpfShotRunner
{
    private sealed partial class ShotSession
    {
    /// <summary>截结果区 + 写结构化证据 + 按场景校验内容。</summary>
    /// <remarks>
    /// 【为什么截图之外还要证据文件】像素只能证明「画出来了」；<c>results-*.json</c> 证明
    /// 「画的是这次查询的数据」。两者一起才能排除「界面空白但有边框」这种假通过 ——
    /// 空白 PNG 也是合法 PNG，只看文件存在等于没验。
    /// </remarks>
    private async Task CaptureScenarioAsync(Scenario scenario, LinqCode.UI.Shell.QueryTabViewModel tab)
    {
        var root = (FrameworkElement)_composition.Window.Content;

        // 布局与结果区渲染都走异步：结果区的重建有 60 ms 的合并窗口，
        // 只 UpdateLayout 一次就截，得到的会是「容器在、内容空」。
        for (var frame = 0; frame < 6; frame++)
        {
            root.UpdateLayout();
            await Task.Delay(60).ConfigureAwait(true);
        }

        var results = FindDescendant<ResultsView>(root)
            ?? throw new InvalidOperationException("主窗口可视树里找不到 ResultsView。");

        // 截图模式下 WebView2 是关的，结果只能落在降级文本里：文本为空就只剩空壳，
        // 截图再「不是白纸」也证明不了内容 —— 这一条必须在截图之前判。
        var fallback = FindDescendants<System.Windows.Controls.TextBox>(results)
            .FirstOrDefault(box => box.Name == "FallbackBox");
        if (fallback is { Visibility: Visibility.Visible, Text.Length: 0 })
        {
            throw new InvalidOperationException($"[{scenario.Name}] 降级文本为空：结果内容没有进入界面。");
        }

        // 先记状态再截图：截图失败（例如被判空白）时，日志里仍有「当时控件长什么样」。
        _note($"rendering results-{scenario.Name}.png（{DescribeResults(results)}）");
        RenderTo(results, Path.Combine(_directory, $"results-{scenario.Name}.png"), 1200, 560);
        _note($"captured results-{scenario.Name}.png");

        WriteEvidence(scenario, tab);
    }

    private void WriteEvidence(Scenario scenario, LinqCode.UI.Shell.QueryTabViewModel tab)
    {
        var items = tab.Chunks.Select(chunk => new
        {
            kind = chunk.Kind.ToString(),
            title = chunk.Title,
            htmlChars = chunk.Html?.Length ?? 0,
            textChars = chunk.Text?.Length ?? 0,
            gridRows = chunk.Grid?.Rows.Count ?? 0,
            hasNeedle = (chunk.Text ?? chunk.Html ?? string.Empty)
                .Contains(scenario.Needle, StringComparison.Ordinal),
        }).ToArray();

        File.WriteAllText(
            Path.Combine(_directory, $"results-{scenario.Name}.json"),
            JsonSerializer.Serialize(new { scenario = scenario.Name, chunks = items.Length, items }, RunJson),
            new UTF8Encoding(false));

        _note($"[{scenario.Name}] evidence: {items.Length} chunks, " +
              $"text={items.Sum(item => item.textChars)}, grid={items.Sum(item => item.gridRows)} rows, " +
              $"html={items.Sum(item => item.htmlChars)} chars");

        // 判据一：必须有结果块。空结果区意味着「查询跑了但没进界面」。
        if (items.Length == 0)
        {
            throw new InvalidOperationException($"[{scenario.Name}] 结果区没有任何结果块。");
        }

        // 判据二：内容不能全空。错误块也算内容（它带 message），但三者都空说明块是空壳。
        if (items.All(item => item.htmlChars == 0 && item.textChars == 0 && item.gridRows == 0))
        {
            throw new InvalidOperationException($"[{scenario.Name}] 结果块全是空的。");
        }

        // 判据三：内容与脚本对得上。这条字符串是「拿到的确实是这次查询的结果」的证据。
        if (!items.Any(item => item.hasNeedle))
        {
            throw new InvalidOperationException(
                $"[{scenario.Name}] 结果内容与脚本不符：找不到「{scenario.Needle}」。");
        }
    }

    private static readonly JsonSerializerOptions RunJson = new() { WriteIndented = true };

    /// <summary>把结果区的实际状态写进日志：空白图到底是「没数据」还是「WebView 崩了」要靠它区分。</summary>
    private static string DescribeResults(ResultsView results)
    {
        var webView = FindDescendant<Microsoft.Web.WebView2.Wpf.WebView2>(results);
        string core;
        try
        {
            core = webView?.CoreWebView2 is null ? "null" : "ok";
        }
        catch (InvalidOperationException)
        {
            core = "crashed";
        }

        var fallback = FindDescendants<System.Windows.Controls.TextBox>(results)
            .FirstOrDefault(box => box.Name == "FallbackBox");
        return $"webview={webView?.Visibility.ToString() ?? "none"}, core={core}, " +
               $"fallback={fallback?.Visibility.ToString() ?? "none"}, fallbackText={fallback?.Text.Length ?? 0}";
    }

    private static T? FindDescendant<T>(DependencyObject root)
        where T : DependencyObject
    {
        foreach (var child in Descendants(root))
        {
            if (child is T match)
            {
                return match;
            }
        }

        return null;
    }

    private static IEnumerable<T> FindDescendants<T>(DependencyObject root)
        where T : DependencyObject
    {
        foreach (var child in Descendants(root))
        {
            if (child is T match)
            {
                yield return match;
            }
        }
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var index = 0; index < count; index++)
        {
            var child = VisualTreeHelper.GetChild(root, index);
            yield return child;
            foreach (var nested in Descendants(child))
            {
                yield return nested;
            }
        }
    }
    }
}
