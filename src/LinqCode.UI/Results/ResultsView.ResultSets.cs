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
using LinqCode.Core.Results;
using LinqCode.UI.Debugging;
using LinqCode.UI.Localization;
using LinqCode.UI.Shell;
using LinqCode.UI.Themes;
using Microsoft.Web.WebView2.Core;
using System.Text.Json;

namespace LinqCode.UI.Results;

public partial class ResultsView
{
    /// <summary>供工具栏“结果/表格”按钮调用：展开结果区并切回结果页签。</summary>
    public void ShowResults()
    {
        if (!IsInitialized)
        {
            return;
        }

        _collapsed = false;
        ResultsTab.IsChecked = true;
        ShowTab("results");
    }

    private void OnTabChecked(object sender, RoutedEventArgs e)
    {
        if (!IsInitialized || sender is not FrameworkElement { Tag: string tag })
        {
            return;
        }

        ShowTab(tag);
    }

    private void ShowTab(string tag)
    {
        // 先按需实例化当前页签的内容，再切可见性，避免空页签闪一下。
        EnsureTabContent(tag);
        _activeTab = tag;
        Body.Visibility = _collapsed ? Visibility.Collapsed : Visibility.Visible;
        ResultsHost.Visibility = tag == "results" ? Visibility.Visible : Visibility.Collapsed;
        ExpressionHost.Visibility = tag == "expression" ? Visibility.Visible : Visibility.Collapsed;
        SqlHost.Visibility = tag == "sql" ? Visibility.Visible : Visibility.Collapsed;
        Inspection.Visibility = tag == "inspection" ? Visibility.Visible : Visibility.Collapsed;
        SyntaxTable.Visibility = tag == "syntax" ? Visibility.Visible : Visibility.Collapsed;
        DebugHost.Visibility = tag == "debug" ? Visibility.Visible : Visibility.Collapsed;
        AiHost.Visibility = tag == "ai" ? Visibility.Visible : Visibility.Collapsed;
        InspectionTools.Visibility = tag == "inspection" ? Visibility.Visible : Visibility.Collapsed;

        if (tag != "syntax")
        {
            // 离开 Syntax 页签就把编辑器里的高亮收掉，免得留下一个没有出处的色块。
            SyntaxSpanSelected?.Invoke(this, SyntaxSpanSelection.None);
        }

        if (tag == "results")
        {
            Rebuild();
        }

        if (tag is "expression" or "syntax")
        {
            _ = EnsureSyntaxThenRefreshAsync();
        }

        RefreshAuxiliaryTexts();
        if (tag == "inspection")
        {
            ApplyPaneToggles();
            MaybeLoadInspection();
        }
    }

    private void UpdateResultSets(IReadOnlyList<ResultChunk> gridChunks)
    {
        var selected = ResultSetPicker.SelectedIndex;
        var items = new ResultSetItem[gridChunks.Count];
        for (var index = 0; index < gridChunks.Count; index++)
        {
            var chunk = gridChunks[index];
            // 流式到达时只转换新增块；命中缓存直接复用，避免每 60ms 重算所有行。
            var rows = _rowCache.GetOrAdd(chunk);
            var title = string.IsNullOrEmpty(chunk.Title)
                ? (LocalizationHub.Current?.Format("Grid.ResultSet", index + 1) ?? $"Result {index + 1}")
                : chunk.Title;
            // TotalRows 为 null 就是被行数上限截断（载荷里唯一的信号）。
            items[index] = new ResultSetItem(title, rows, chunk.Grid!.TotalRows is null);
        }

        // 换文档/清空后淘汰旧块，避免长期持有已不显示的大表。
        _rowCache.RetainOnly(gridChunks);

        _resultSets = items;
        ResultSetPicker.ItemsSource = items;
        ResultSetPicker.DisplayMemberPath = nameof(ResultSetItem.Title);
        ResultSetPicker.SelectedIndex = selected >= 0 && selected < items.Length ? selected : 0;
        if (items.Length <= 1)
        {
            GridResults.HasMore = items[0].HasMore;
            GridResults.Source = items[0].Rows;
        }
    }

    private void OnResultSetChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ResultSetPicker.SelectedItem is ResultSetItem item)
        {
            GridResults.HasMore = item.HasMore;
            GridResults.Source = item.Rows;
        }
    }

    private sealed record ResultSetItem(string Title, IReadOnlyList<IDictionary<string, string?>> Rows, bool HasMore);

    /// <summary>混合输出里 Grid 块不能走独立 GridHost，否则会退化成空文本而从结果页消失。</summary>
    private static void AppendGridHtml(StringBuilder builder, ResultChunk chunk)
    {
        var grid = chunk.Grid!;
        if (!string.IsNullOrEmpty(chunk.Title))
        {
            builder.Append("<div class=\"lp-title\">")
                .Append(WebUtility.HtmlEncode(chunk.Title))
                .Append("</div>");
        }

        builder.Append("<table class=\"lp-table\"><thead><tr>");
        foreach (var column in grid.Columns)
        {
            builder.Append("<th>").Append(WebUtility.HtmlEncode(column)).Append("</th>");
        }

        builder.Append("</tr></thead><tbody>");
        foreach (var row in grid.Rows)
        {
            builder.Append("<tr>");
            for (var index = 0; index < grid.Columns.Count; index++)
            {
                var text = index < row.Count ? row[index] : null;
                builder.Append("<td>")
                    .Append(WebUtility.HtmlEncode(text ?? "null"))
                    .Append("</td>");
            }

            builder.Append("</tr>");
        }

        builder.Append("</tbody></table>");
        if (grid.TotalRows is null)
        {
            // 与内核 GridTextFormatter.BuildHtml 的截断提示同义：混合输出里也必须是「还有更多」的样子。
            builder.Append("<div class=\"lp-note\">")
                .Append(WebUtility.HtmlEncode(LocalizationHub.Current?["Grid.Truncated"] ?? "(truncated)"))
                .Append("</div>");
        }
    }

}
