using System.IO;
using System.Text;
using LinqCode.Arc.Services;
using LinqCode.Arc.Services.Documents;
using LinqCode.Arc.Services.Explorer;
using LinqCode.Arc.Services.Output;
using LinqCode.Arc.Services.Plugins;
using LinqCode.Arc.Services.Results;
using LinqCode.Arc.Shell;
using Microsoft.Extensions.DependencyInjection;

namespace LinqCode.Arc.Verification;

/// <summary>
/// 无界面冒烟：用同一套组合根跑两个标签，把结果写成文本报告。
/// </summary>
/// <remarks>
/// 存在的理由很实际：界面能开起来不代表功能接通了。这里断言的正是那条链路——
/// 编译 → 会话 → 结果块 → 文档模型，任何一环断开，报告里就没有「表格」行。
/// 跑两个标签而不是一个，是为了顺带证明「每个文档各有一套会话与结果集合」，
/// 一个标签跑崩或跑空，不会把另一个的结果冲掉。
/// <para>
/// 它同时是「服务层可以脱离界面单独跑」的证据：这里没有创建任何 Avalonia 对象。
/// </para>
/// </remarks>
internal static class SmokeRunner
{
    /// <summary>纯表格查询：只有 <c>Dump()</c>，没有任何标量，用来验证原生表格路径。</summary>
    private const string GridOnlyCode = """
        var rows = Enumerable.Range(1, 12)
            .Select(index => new { 序号 = index, 平方 = index * index, 名称 = $"行 {index}" })
            .ToArray();

        rows.Dump("平方表");
        """;

    /// <summary>第二个标签的代码：只产出一条文本，跟第一个标签的表格泾渭分明。</summary>
    private const string SecondDocumentCode = """
        var label = "标签二";
        $"{label}：这段代码在第二个文档里执行".Dump("隔离验证");
        """;

    public static int Run(string[] args)
    {
        var output = ArgumentValue(args, "--out")
            ?? Path.Combine(Environment.CurrentDirectory, "artifacts", "arc-smoke.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output))!);

        // 没有消息循环，回写直接在当前线程执行。
        var provider = ArcComposition.Create(new ArcStartupOptions
        {
            Post = action => action(),
            // 冒烟不扫插件目录：这台机器上没有插件，扫了只会多等几毫秒。
            PluginsEnabled = false,
        });
        using var providerScope = new AsyncDisposeScope(provider);

        var documents = provider.GetRequiredService<ArcDocumentHost>();
        var explorer = provider.GetRequiredService<ArcExplorerService>();
        var plugins = provider.GetRequiredService<ArcPluginService>();
        var shell = new ShellViewModel(documents, plugins, explorer);

        var first = documents.SelectedDocument
            ?? throw new InvalidOperationException("文档宿主开局应该自带一个文档。");
        first.RunAsync().GetAwaiter().GetResult();

        var second = documents.NewDocument(SecondDocumentCode);
        second.RunAsync().GetAwaiter().GetResult();

        // 纯表格：结果全是表格时才走原生 DataGrid 路径（混合输出走块列表），两条路都要有证据。
        var grid = documents.NewDocument(GridOnlyCode);
        grid.RunAsync().GetAwaiter().GetResult();

        // 表达式查询：表达式页签只有这种查询才有内容。
        // 表达式要自包含：新文档里没有上一段代码里的 orders。
        var expression = documents.NewDocument("Enumerable.Range(1, 5).Sum()");
        expression.Language = "C# Expression";
        expression.RunAsync().GetAwaiter().GetResult();
        expression.Output.SelectTabAsync(OutputTab.Expression).GetAwaiter().GetResult();

        // 语法页与检查页要真去跑 Roslyn 与反编译：冒烟报告里给出真实行数，别只在界面里点。
        first.Output.SelectTabAsync(OutputTab.Syntax).GetAwaiter().GetResult();

        // 选中一行：属性栏与路径栏只有选中后才有内容，报告里得能看到「12 项属性 / N 级路径」。
        var syntax = first.Output.Syntax;
        if (syntax.Rows.Count > 1)
        {
            syntax.SelectRow(syntax.Rows[1].Index);
        }

        first.Output.SelectTabAsync(OutputTab.Inspection).GetAwaiter().GetResult();
        first.Output.SelectTabAsync(OutputTab.Sql).GetAwaiter().GetResult();

        // 资源管理器：扫一次脚本目录（大概率是空的，报告里如实写）。
        shell.Explorer.Reload();

        var report = Describe(shell);
        File.WriteAllText(output, report, new UTF8Encoding(false));

        // 原始 HTML 单独存一份：前端把表格块解析成原生表格，出问题时先看原文再怀疑解析器。
        if (first.RawHtml.Count > 0)
        {
            File.WriteAllText(Path.ChangeExtension(output, ".html"), first.RawHtml[0], new UTF8Encoding(false));
        }

        var ok = first.Results.Count > 0 && second.Results.Count > 0
            && string.Equals(second.Title, "Query2.linq", StringComparison.Ordinal);
        return ok ? 0 : 1;
    }

    private static string Describe(ShellViewModel shell)
    {
        var builder = new StringBuilder();
        builder.AppendLine($"文档数：{shell.Documents.Documents.Count}");
        builder.AppendLine($"当前标签：{shell.Documents.SelectedDocument?.Title ?? "(无)"}");
        builder.AppendLine($"脚本目录：{shell.Explorer.ScriptsRoot}（{shell.Explorer.Scripts.Count} 个脚本）");
        builder.AppendLine($"插件：{shell.Plugins.StatusText}");
        builder.AppendLine();

        foreach (var document in shell.Documents.Documents)
        {
            builder.AppendLine($"[{document.Title}{(document.IsSelected ? " · 选中" : string.Empty)}]");
            builder.AppendLine($"  语言：{document.Language}；运行时：{document.Runtime.DisplayLabel}");
            builder.AppendLine($"  状态：{document.StatusText}");
            builder.AppendLine($"  耗时：{document.ElapsedText}");
            builder.AppendLine($"  结果块：{document.Results.Count}");
            builder.AppendLine(
                $"  输出面板：页签={document.Output.SelectedTabTitle}；结果集={document.Output.ResultSets.Count}"
                + $"；纯表格={document.Output.IsGridOnly}"
                + $"；分页={document.Output.Pager.RowsText}"
                + (string.IsNullOrEmpty(document.Output.Pager.PageText)
                    ? string.Empty
                    : $"，{document.Output.Pager.PageText}"));
            if (document.Output.Syntax.TotalRows > 0)
            {
                var syntax = document.Output.Syntax;
                builder.AppendLine(
                    $"  语法树：{syntax.TotalRows} 行（可见 {syntax.Rows.Count}）"
                    + $"；关系图 {syntax.GraphNodes.Count} 个节点"
                    + $"；属性 {syntax.Detail.Properties.Count} 项"
                    + (syntax.Detail.Path.Count > 0 ? $"；路径 {syntax.Detail.Path.Count} 级" : string.Empty));
            }

            if (document.Output.Inspection.Methods.Count > 0)
            {
                // 行集合里还夹着方法标题和原生提示，统计只算真正的指令/伪代码行。
                var inspection = document.Output.Inspection;
                builder.AppendLine(
                    $"  反编译：{inspection.Methods.Count} 个方法"
                    + $"；IL {inspection.IlLines.Count(line => line.IsCode)} 行"
                    + $"；C# {inspection.CSharpLines.Count(line => line.IsCode)} 行"
                    + $"；原生 {inspection.NativeLines.Count(line => line.IsCode)} 条"
                    + (string.IsNullOrEmpty(inspection.NativeNotes)
                        ? string.Empty
                        : $"；原生提示：{FirstLine(inspection.NativeNotes)}")
                    + (inspection.IsNativeEmpty
                        && !string.IsNullOrEmpty(inspection.NativeEmptyHint)
                            ? $"；原生空：{FirstLine(inspection.NativeEmptyHint)}"
                            : string.Empty));
            }
            else if (!string.IsNullOrEmpty(document.Output.Inspection.EmptyHint))
            {
                builder.AppendLine($"  反编译：{FirstLine(document.Output.Inspection.EmptyHint)}");
            }

            if (document.Output.HasExpressionText)
            {
                builder.AppendLine($"  表达式树：{document.Output.ExpressionText.Length} 字符");
            }
            foreach (var item in document.Results)
            {
                builder.AppendLine("  " + item switch
                {
                    GridResult grid => $"- 表格 {grid.Title}：{grid.Columns.Count} 列，{grid.Rows.Count} 行"
                        + $"；表头={string.Join(" | ", grid.Columns.Select(column => column.Header))}"
                        + (grid.Rows.Count > 0
                            ? $"；首行={string.Join(" | ", grid.Rows[0].Cells.Select(cell => cell.Text))}"
                            : string.Empty),
                    TextResult text => $"- 文本 {text.Title}：{FirstLine(text.Text)}",
                    ChartResult chart => $"- 图表 {chart.Title}：{chart.Spec.Kind}，"
                        + $"{chart.Spec.Series.Count} 个系列，{chart.Spec.Categories.Count} 个分类",
                    ErrorResult error => $"- 错误 {error.Title}：{FirstLine(error.Message)}",
                    DiagnosticResult diagnostic => $"- 诊断 {diagnostic.Code}{diagnostic.Location}：{diagnostic.Message}",
                    _ => $"- {item.GetType().Name}",
                });
            }

            builder.AppendLine();
        }

        return builder.ToString();
    }

    private static string FirstLine(string text)
    {
        var index = text.IndexOfAny(['\r', '\n']);
        var line = index < 0 ? text : text[..index];
        return line.Length <= 120 ? line : line[..120] + "…";
    }

    private static string? ArgumentValue(string[] args, string name)
    {
        var index = Array.IndexOf(args, name);
        return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
    }
}
