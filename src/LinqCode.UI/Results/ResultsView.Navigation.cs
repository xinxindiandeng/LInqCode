using System.Collections;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using LinqCode.Abstractions.Results;
using LinqCode.Localization;
using LinqCode.UI.Debugging;
using LinqCode.UI.Localization;
using LinqCode.UI.Shell;
using LinqCode.UI.Themes;
using Microsoft.Web.WebView2.Core;
using System.Text.Json;

namespace LinqCode.UI.Results;

public partial class ResultsView
{
    /// <summary>超过 WebView2 的 2 MB 限制时写到本地目录，通过虚拟主机导航。</summary>
    /// <returns>导航是否真的发起了；false 表示页面不可用，调用方不能把它当成可追加的底稿。</returns>
    private bool NavigateToHtml(string html, long byteCount)
    {
        var core = Core;
        if (core is null)
        {
            return false;
        }

        if (html.Length <= 1_000_000 && byteCount <= NavigateToStringLimit)
        {
            WebView.NavigateToString(html);
            return true;
        }

        if (!_resultsHostMapped)
        {
            WebView.NavigateToString(BuildSizeLimitPage());
            return false;
        }

        try
        {
            Directory.CreateDirectory(ResultsFolder);
            var path = Path.Combine(ResultsFolder, $"result-{Guid.NewGuid():N}.html");
            File.WriteAllText(path, html, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            // 导航是异步的：上一份页面可能仍在显示，清理时两份都要保留。
            var previous = _currentHtmlFile;
            _currentHtmlFile = path;
            core.Navigate($"https://{ResultsHostName}/{Path.GetFileName(path)}");
            CleanupResultFiles(path, previous);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            WebView.NavigateToString(BuildSizeLimitPage(ex.Message));
            return false;
        }
    }

    /// <summary>清理过期结果页；keep 是即将显示的，previous 是导航尚未切走的上一份。</summary>
    private static void CleanupResultFiles(string keep, string? previous = null)
    {
        try
        {
            if (!Directory.Exists(ResultsFolder))
            {
                return;
            }

            var cutoff = DateTime.UtcNow.AddDays(-1);
            var files = Directory.EnumerateFiles(ResultsFolder, "result-*.html")
                .Select(path => new FileInfo(path))
                .OrderByDescending(file => file.LastWriteTimeUtc)
                .ToArray();
            for (var i = 0; i < files.Length; i++)
            {
                var file = files[i];
                if (string.Equals(file.FullName, keep, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(file.FullName, previous, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (i >= 10 || file.LastWriteTimeUtc < cutoff)
                {
                    try
                    {
                        file.Delete();
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        // 浏览器仍占用时留到下次清理。
                        Debug.WriteLine($"删除过期结果文件失败：{ex}");
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Debug.WriteLine($"清理结果文件失败：{ex}");
        }
    }

    private static string BuildSizeLimitPage(string? detail = null)
    {
        var theme = ThemeManager.IsDark ? "dark" : "light";
        var loc = LocalizationHub.Current;
        var message = string.IsNullOrEmpty(detail)
            ? loc?["Results.WebView.SizeLimit"] ?? "输出超过 WebView 单页上限，已停止渲染。请减少 Dump 内容后重试。"
            : loc?.Format("Results.WebView.SizeLimitDetail", detail)
                ?? "输出超过 WebView 单页上限，且无法写入结果目录：" + detail;
        return $$"""
            <!DOCTYPE html><html data-theme="{{theme}}"><head><meta charset="utf-8" />
            <style>body{margin:0;padding:24px;font:13px "Segoe UI","Microsoft YaHei UI",sans-serif;
              background:{{(theme == "dark" ? "#1e1e1e" : "#fff")}};color:{{(theme == "dark" ? "#d4d4d4" : "#1f1f1f")}};}</style>
            </head><body>{{WebUtility.HtmlEncode(message)}}</body></html>
            """;
    }

}
