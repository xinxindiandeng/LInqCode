using System.Diagnostics;
using System.Text;
using Lp.Abstractions.Execution;
using Lp.Abstractions.Semantic;
using Lp.Core.Queries;
using Lp.Runtime.Semantic;
using Xunit;

namespace Lp.Runtime.Tests;

public sealed class SemanticServiceTests
{
    private static readonly DocumentSnapshot Hello = DocumentSnapshot.FromCode(
        "\"hello\".ToU",
        new CompileOptions { QueryDirectory = Path.GetTempPath() });

    [Fact]
    public async Task MemberCompletionReturnsSymbols()
    {
        var service = new RoslynSemanticService();

        var items = await service.GetCompletionsAsync(Hello, Hello.Document.Code.Length, CancellationToken.None);

        var upper = Assert.Single(items, item => item.DisplayText == "ToUpper" && item.Detail?.Contains("string.ToUpper()", StringComparison.Ordinal) == true);
        Assert.Equal("Method", upper.Kind);
        Assert.Equal(8, upper.ReplacementStart);
        Assert.Equal(3, upper.ReplacementLength);
    }

    [Fact]
    public async Task TopLevelCompletionFindsTypes()
    {
        var snapshot = DocumentSnapshot.FromCode(
            "Conso",
            new CompileOptions { QueryDirectory = Path.GetTempPath() });

        var items = await new RoslynSemanticService()
            .GetCompletionsAsync(snapshot, snapshot.Document.Code.Length, CancellationToken.None);

        Assert.Contains(items, item => item.DisplayText == "Console" && item.Kind == "Class");
    }

    [Fact]
    public async Task DiagnosticsMapToUserLines()
    {
        var snapshot = DocumentSnapshot.FromCode(
            "int x = 1;\nvar y = ;",
            new CompileOptions { QueryDirectory = Path.GetTempPath() });

        var diagnostics = await new RoslynSemanticService()
            .GetDiagnosticsAsync(snapshot, CancellationToken.None);

        var error = Assert.Single(diagnostics, item => item.IsError);
        Assert.Equal(2, error.StartLine);
        Assert.True(error.StartColumn > 1);
        Assert.Null(error.FilePath);
    }

    [Fact]
    public async Task QuickInfoDescribesSymbol()
    {
        var snapshot = DocumentSnapshot.FromCode(
            "Console.WriteLine(\"hi\");",
            new CompileOptions { QueryDirectory = Path.GetTempPath() });

        var info = await new RoslynSemanticService()
            .GetQuickInfoAsync(snapshot, 2, CancellationToken.None);

        Assert.NotNull(info);
        Assert.Contains("Console", info.Text);
        Assert.Equal(0, info.Start);
        Assert.Equal("Console".Length, info.Length);
    }

    /// <summary>
    /// 悬停要给出"这个类是干什么的"——框架类型的解释只可能来自引用程序集的 XML 文档注释。
    /// </summary>
    /// <remarks>
    /// 这条断言是在验"引用上真的挂了 <c>DocumentationProvider</c>"。少了它，
    /// <c>GetDocumentationCommentXml()</c> 一律返回空，界面看起来就是"文档功能没做"。
    /// </remarks>
    [Fact]
    public async Task QuickInfoCarriesFrameworkDocumentation()
    {
        var snapshot = DocumentSnapshot.FromCode(
            "Console.WriteLine(\"hi\");",
            new CompileOptions { QueryDirectory = Path.GetTempPath() });

        var info = await new RoslynSemanticService()
            .GetQuickInfoAsync(snapshot, 2, CancellationToken.None);

        Assert.NotNull(info);
        Assert.Equal("Class", info.Kind);
        Assert.Equal("System.Console", info.QualifiedName);
        Assert.Equal("System", info.Container);
        Assert.False(string.IsNullOrWhiteSpace(info.AssemblyName));
        Assert.False(
            string.IsNullOrWhiteSpace(info.Documentation),
            $"未能取到 System.Console 的文档注释（程序集 {info.AssemblyName}）。");
    }

    /// <summary>选定的 .NET 版本必须同时作用于编译与语义分析，否则编辑器会按宿主版本一路误报。</summary>
    [Fact]
    public async Task SelectedRuntimeDrivesSemanticReferences()
    {
        if (RuntimeInventory.FindReferenceDirectory("8.0") is null)
        {
            return;
        }

        var options = new CompileOptions { QueryDirectory = Path.GetTempPath(), RuntimeVersion = "8.0" };
        var snapshot = DocumentSnapshot.FromCode("Console.WriteLine(1);", options);

        var info = await new RoslynSemanticService()
            .GetQuickInfoAsync(snapshot, 2, CancellationToken.None);

        Assert.NotNull(info);
        // .NET 8 的引用包里 System.Console 属于 System.Console.dll，文档也随之来自该包的 xml。
        Assert.Contains("Console", info.QualifiedName, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RenameUpdatesAllOccurrences()
    {
        const string code = "int count = 1;\ncount++;\nConsole.WriteLine(count);";
        var snapshot = DocumentSnapshot.FromCode(code, new CompileOptions { QueryDirectory = Path.GetTempPath() });

        var result = await new RoslynSemanticService()
            .RenameAsync(snapshot, 5, "total", CancellationToken.None);

        Assert.True(result.Success, result.ErrorMessage);
        Assert.Equal(3, result.Edits.Count);
        Assert.Equal(
            "int total = 1;\ntotal++;\nConsole.WriteLine(total);",
            Apply(code, result.Edits));
    }

    [Fact]
    public async Task ChineseIdentifiersSurviveFormattingAndRename()
    {
        const string code = "int 数量=1;\r\nConsole.WriteLine( 数量 );";
        var snapshot = DocumentSnapshot.FromCode(code, new CompileOptions { QueryDirectory = Path.GetTempPath() });
        var service = new RoslynSemanticService();

        var edits = await service.FormatAsync(snapshot, CancellationToken.None);
        var formatted = Apply(code, edits);
        Assert.Contains("数量", formatted, StringComparison.Ordinal);

        var renameTarget = DocumentSnapshot.FromCode(formatted, snapshot.Options);
        var result = await service.RenameAsync(
            renameTarget,
            formatted.IndexOf("数量", StringComparison.Ordinal),
            "总数",
            CancellationToken.None);

        Assert.True(result.Success, result.ErrorMessage);
        var renamed = Apply(formatted, result.Edits);
        Assert.Contains("总数", renamed, StringComparison.Ordinal);
        Assert.DoesNotContain("数量", renamed, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FormatIsIdempotent()
    {
        const string code = "int  x=1;\nConsole.WriteLine( x );";
        var snapshot = DocumentSnapshot.FromCode(code, new CompileOptions { QueryDirectory = Path.GetTempPath() });
        var service = new RoslynSemanticService();

        var edits = await service.FormatAsync(snapshot, CancellationToken.None);

        Assert.NotEmpty(edits);
        var formatted = Apply(code, edits);
        Assert.Contains("int x = 1;", formatted, StringComparison.Ordinal);

        var second = DocumentSnapshot.FromCode(formatted, snapshot.Options);
        var again = await service.FormatAsync(second, CancellationToken.None);
        Assert.Empty(again);
    }

    [Fact]
    public async Task CompletionAndDiagnosticsStayResponsive()
    {
        var code = string.Join('\n', Enumerable.Range(0, 400).Select(i => $"var value{i} = {i};"));
        var snapshot = DocumentSnapshot.FromCode(code, new CompileOptions { QueryDirectory = Path.GetTempPath() });
        var service = new RoslynSemanticService();

        await service.GetCompletionsAsync(snapshot, code.Length, CancellationToken.None);
        await service.GetDiagnosticsAsync(snapshot, CancellationToken.None);

        var completionWatch = Stopwatch.StartNew();
        var items = await service.GetCompletionsAsync(snapshot, code.Length, CancellationToken.None);
        completionWatch.Stop();

        var diagnosticsWatch = Stopwatch.StartNew();
        await service.GetDiagnosticsAsync(snapshot, CancellationToken.None);
        diagnosticsWatch.Stop();

        Assert.NotEmpty(items);
        Assert.True(completionWatch.ElapsedMilliseconds < 250, $"补全耗时 {completionWatch.ElapsedMilliseconds} ms（AC-UI-SEM-01）");
        Assert.True(diagnosticsWatch.ElapsedMilliseconds < 300, $"诊断耗时 {diagnosticsWatch.ElapsedMilliseconds} ms（AC-UI-SEM-02）");
    }

    private static string Apply(string text, IReadOnlyList<TextEdit> edits)
    {
        var builder = new StringBuilder(text);
        foreach (var edit in edits.OrderByDescending(item => item.Start))
        {
            builder.Remove(edit.Start, edit.Length);
            builder.Insert(edit.Start, edit.NewText);
        }

        return builder.ToString();
    }
}
