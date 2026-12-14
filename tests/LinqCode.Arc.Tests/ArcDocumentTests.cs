using LinqCode.Abstractions.Execution;
using LinqCode.Abstractions.Results;
using LinqCode.Arc.Services.Documents;
using LinqCode.Arc.Services.Results;
using Xunit;

namespace LinqCode.Arc.Tests;

/// <summary>
/// 文档：把功能层的编译/执行结果翻译成结果块。
/// </summary>
/// <remarks>
/// 用桩替换 <see cref="LinqCode.Core.Queries.IQueryCompiler"/> 与 <see cref="IQuerySessionFactory"/>，
/// 断言的是「编排」而不是「Roslyn 能不能编译」——后者由 LinqCode.Runtime.Tests 覆盖。
/// <para>
/// 这些用例全部落在服务层（<c>LinqCode.Arc.Services</c>），构造文档时一次界面类型都不用：
/// 这正是「ui + 服务 + 插件 + 内核」里服务层可独立验证的证据。
/// </para>
/// </remarks>
public sealed class ArcDocumentTests
{
    [Fact]
    public async Task TruncatedGridChunkKeepsThePlusInRowCount()
    {
        var document = Create(
            QueryDoubles.Success("ok"),
            sink => sink.WriteAsync(
                Chunk(ResultPayloadKind.Grid, grid: new GridPayload(["N"], [["1"]], null)),
                CancellationToken.None));

        await document.RunAsync();

        // TotalRows 为 null 是载荷里唯一的截断信号：块上的行数必须带 +，
        // 否则 10000 行的上限结果看起来就是一张完整的表。
        var grid = Assert.IsType<GridResult>(Assert.Single(document.Results));
        Assert.True(grid.HasMore);
        Assert.Equal("1+ 行", grid.RowCountText);
    }

    [Fact]
    public async Task RunPublishesGridAndTextResults()
    {
        var document = Create(
            QueryDoubles.Success("ok"),
            async sink =>
            {
                await sink.WriteAsync(
                    Chunk(ResultPayloadKind.Grid, grid: new GridPayload(["A"], [["1"]], 1)),
                    CancellationToken.None);
                await sink.WriteAsync(Chunk(ResultPayloadKind.Text), CancellationToken.None);
            });

        await document.RunAsync();

        Assert.Equal("完成", document.StatusText);
        Assert.False(document.IsRunning);
        Assert.Equal(2, document.Results.Count);
        Assert.IsType<GridResult>(document.Results[0]);
        Assert.IsType<TextResult>(document.Results[1]);
        Assert.True(document.HasResults);
    }

    [Fact]
    public async Task CompileFailureTurnsDiagnosticsIntoItems()
    {
        var failure = new CompileResult(
            IsSuccess: false,
            Query: null,
            Diagnostics: [new DiagnosticInfo("CS1002", DiagnosticSeverity.Error, "应输入 ;", 2, 3, 2, 4)],
            MissingReferences: [],
            Elapsed: TimeSpan.Zero,
            FromCache: false);

        var document = Create(failure, _ => Task.CompletedTask);

        await document.RunAsync();

        Assert.Equal("编译失败", document.StatusText);
        var diagnostic = Assert.IsType<DiagnosticResult>(Assert.Single(document.Results));
        Assert.Equal("CS1002", diagnostic.Code);
        // 行列是 1 起，直接拼成编辑器习惯的 (行,列)，不做 0 基换算。
        Assert.Equal("(2,3)", diagnostic.Location);
        Assert.True(document.HasError);
    }

    [Fact]
    public async Task SqlQueryReportsMissingConnectionInsteadOfCompiling()
    {
        // 文件头/正文里没有 #kind，但 SELECT 开头的东西按 SQL 检测——这条走的是自动检测，
        // 与下面那条「用户显式选了 SQL」是两条不同的入口，不能只测一条。
        var document = Create(QueryDoubles.Success("ok"), _ => Task.CompletedTask);
        document.Code = "SELECT * FROM Orders";

        await document.RunAsync();

        Assert.Equal("需要连接", document.StatusText);
        Assert.IsType<ErrorResult>(Assert.Single(document.Results));
        Assert.True(document.HasError);
    }

    [Fact]
    public async Task LanguageOverrideWinsOverDetection()
    {
        var document = Create(QueryDoubles.Success("ok"), _ => Task.CompletedTask);

        Assert.True(document.IsFrameworkSelectorVisible);
        document.Language = "SQL";

        await document.RunAsync();

        // 一段合法 C#，被下拉强制当 SQL 处理：说明「选了什么就按什么跑」，不再偷偷检测。
        Assert.Equal("需要连接", document.StatusText);
        Assert.False(document.IsFrameworkSelectorVisible);
    }

    [Fact]
    public async Task RuntimeFailureKeepsTheErrorMessage()
    {
        var document = Create(QueryDoubles.Success("ok"), sink => sink.WriteAsync(
            Chunk(ResultPayloadKind.Error, error: new ErrorPayload("E1", "Error.Unexpected", "除零了", "at Foo()")),
            CancellationToken.None));

        await document.RunAsync();

        var error = Assert.IsType<ErrorResult>(Assert.Single(document.Results));
        Assert.Contains("除零了", error.Message, StringComparison.Ordinal);
        Assert.Contains("at Foo()", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SecondRunClearsPreviousResults()
    {
        var document = Create(
            QueryDoubles.Success("ok"),
            sink => sink.WriteAsync(Chunk(ResultPayloadKind.Text), CancellationToken.None));

        await document.RunAsync();
        await document.RunAsync();

        Assert.Single(document.Results);
    }

    [Fact]
    public async Task HtmlChunkIsBothParsedAndKeptRaw()
    {
        // 界面把 HTML 拆成原生块显示，同时保留原文：验收时要能拿解析结果跟原文对照，
        // 否则「表格少了一列」这类偏差只能靠肉眼。
        const string html = """
            <div class="lp-dump"><table class="lp-table"><tr><th>#</th></tr>
            <tr><td class="lp-type">1</td></tr></table></div>
            """;

        var document = Create(
            QueryDoubles.Success("ok"),
            sink => sink.WriteAsync(
                // 参数顺序：Text 在前、Html 在后，别把 HTML 塞进 Text——那会走纯文本分支，表格永远出不来。
                new ResultChunk("q", 1, ResultPayloadKind.Html, "Dump", null, html, null, DateTimeOffset.UnixEpoch),
                CancellationToken.None));

        await document.RunAsync();

        Assert.IsType<GridResult>(Assert.Single(document.Results));
        Assert.Equal(html, Assert.Single(document.RawHtml));
    }

    [Fact]
    public async Task ChunkPumpKeepsOrderAndStartsFreshRoundEachRun()
    {
        // 结果泵从「ConcurrentQueue + Interlocked 单飞 + 自旋」换成 Channel 后，
        // 两条契约必须原样保住：①大量块的上屏顺序 = 入队顺序；②第二轮换新通道，不残留上一轮。
        var document = Create(
            QueryDoubles.Success("ok"),
            async sink =>
            {
                for (var index = 0; index < 60; index++)
                {
                    await sink.WriteAsync(
                        new ResultChunk(
                            "q",
                            index,
                            ResultPayloadKind.Text,
                            "T" + index.ToString(System.Globalization.CultureInfo.InvariantCulture),
                            "text",
                            null,
                            null,
                            DateTimeOffset.UnixEpoch),
                        CancellationToken.None);
                }
            });

        await document.RunAsync();

        Assert.Equal(60, document.Results.Count);
        for (var index = 0; index < 60; index++)
        {
            Assert.Equal(
                "T" + index.ToString(System.Globalization.CultureInfo.InvariantCulture),
                document.Results[index].Title);
        }

        await document.RunAsync();

        Assert.Equal(60, document.Results.Count);
        Assert.Equal("T0", document.Results[0].Title);
    }

    [Fact]
    public void LanguageOptionsStartWithStatementsSoTheDefaultNeedsNoOverride()
    {
        // 默认项与服务端「按文件头 + 自动检测」共存：只有用户真的改过下拉才覆盖检测。
        // 默认项一旦不是 Statement(s)，一打开界面就等于替用户做了选择。
        Assert.Equal("C# Statement(s)", ArcDocument.LanguageOptions[0]);

        var document = Create(QueryDoubles.Success("ok"), _ => Task.CompletedTask);
        Assert.Equal("C# Statement(s)", document.Language);
        Assert.True(document.IsFrameworkSelectorVisible);
    }

    [Fact]
    public void TogglingMyExtensionsWritesHeaderDirective()
    {
        var document = Create(QueryDoubles.Success("ok"), _ => Task.CompletedTask);

        Assert.True(document.MyExtensionsEnabled);

        document.MyExtensionsEnabled = false;

        Assert.True(document.HeaderSnapshot.DisableMyExtensions);
        Assert.False(document.MyExtensionsEnabled);
        Assert.Contains("DisableMyExtensions", document.Code, StringComparison.Ordinal);
    }

    [Fact]
    public void NuGetReferencesAreWrittenIntoTheHeaderAndRemovedCaseInsensitively()
    {
        var document = Create(QueryDoubles.Success("ok"), _ => Task.CompletedTask);

        document.AddNuGetReference("Newtonsoft.Json", "13.0.3");
        Assert.Contains("Newtonsoft.Json", document.Code, StringComparison.Ordinal);
        Assert.Equal("13.0.3", Assert.Single(document.NuGetReferences).Version);

        // 同一 Id 再装一次是改版本，不是追加第二行。
        document.AddNuGetReference("Newtonsoft.Json", "12.0.1");
        Assert.Equal("12.0.1", Assert.Single(document.NuGetReferences).Version);

        document.RemoveNuGetReference("newtonsoft.json");
        Assert.Empty(document.NuGetReferences);
    }

    [Fact]
    public async Task RestoredReferencesReachTheCompilerOnRun()
    {
        var compiler = new StubCompiler(QueryDoubles.Success("ok"));
        var restorer = new StubRestorer("C:\\cache\\newtonsoft.json\\13.0.3\\lib\\netstandard2.0\\Newtonsoft.Json.dll");
        var document = new ArcDocument(
            compiler,
            new StubSessionFactory(_ => Task.CompletedTask),
            QueryDoubles.Options,
            post: action => action(),
            restorer: restorer);

        document.AddNuGetReference("Newtonsoft.Json", "13.0.3");
        await document.RunAsync();

        var package = Assert.Single(restorer.Restored);
        Assert.Equal("Newtonsoft.Json", package.Id);
        Assert.Equal("13.0.3", package.Version);
        Assert.Single(compiler.LastOptions!.AdditionalReferences);
    }

    [Fact]
    public async Task ChangingNestingLevelRebuildsResultsWithoutRerunning()
    {
        // 折叠层级是「看」的状态，不是数据：改它只该重排已有结果，
        // 绝不能把查询再跑一遍（查询可能有副作用，重跑一次等于背着用户做了一次写操作）。
        const string html = """
            <div class="lp-dump"><table class="lp-table" data-lp-name="订单"><tr><th>订单</th><th>Value</th></tr>
            <tr><td class="lp-key">Id</td><td><span class="lp-number">1</span></td></tr>
            <tr><td class="lp-key">客户</td><td><table class="lp-table" data-lp-name="客户"><tr><th>客户</th><th>Value</th></tr>
            <tr><td class="lp-key">Name</td><td><span class="lp-string">张三</span></td></tr>
            <tr><td class="lp-key">City</td><td><span class="lp-string">成都</span></td></tr></table></td></tr></table></div>
            """;

        var runs = 0;
        var document = Create(
            QueryDoubles.Success("ok"),
            sink =>
            {
                runs++;
                return sink.WriteAsync(
                    new ResultChunk("q", 1, ResultPayloadKind.Html, "订单", null, html, null, DateTimeOffset.UnixEpoch),
                    CancellationToken.None);
            });

        await document.RunAsync();
        var expanded = Assert.IsType<GridResult>(Assert.Single(document.Results));
        Assert.Contains("张三", expanded.Rows[1].Cells[1].Text, StringComparison.Ordinal);
        Assert.Equal(LinqCode.Core.Results.ResultNesting.ShowAll, document.ResultsNestingLevel);

        await document.SetResultsNestingLevelAsync(0);

        var collapsed = Assert.IsType<GridResult>(Assert.Single(document.Results));
        Assert.Equal("客户 {2}", collapsed.Rows[1].Cells[1].Text);
        Assert.Equal(0, document.ResultsNestingLevel);
        Assert.Equal(1, runs);

        // 展开回来必须逐字还原：折叠不能是「有损的一次性操作」。
        await document.SetResultsNestingLevelAsync(LinqCode.Core.Results.ResultNesting.ShowAll);

        var restored = Assert.IsType<GridResult>(Assert.Single(document.Results));
        Assert.Contains("张三", restored.Rows[1].Cells[1].Text, StringComparison.Ordinal);
        Assert.Equal(1, runs);
    }

    [Fact]
    public async Task ChangingNestingLevelNotifiesResultsOnlyOnce()
    {
        // 整体重排必须是「一次 Reset」：逐条 Clear+Add 会发 N 次通知，
        // 绑定的列表在两次通知之间重建，重入即「集合已修改」。
        const string html = """
            <div class="lp-dump"><table class="lp-table" data-lp-name="订单"><tr><th>订单</th><th>Value</th></tr>
            <tr><td class="lp-key">Id</td><td><span class="lp-number">1</span></td></tr>
            <tr><td class="lp-key">客户</td><td><table class="lp-table" data-lp-name="客户"><tr><th>客户</th><th>Value</th></tr>
            <tr><td class="lp-key">Name</td><td><span class="lp-string">张三</span></td></tr></table></td></tr></table></div>
            """;

        var document = Create(
            QueryDoubles.Success("ok"),
            sink => sink.WriteAsync(
                new ResultChunk("q", 1, ResultPayloadKind.Html, "订单", null, html, null, DateTimeOffset.UnixEpoch),
                CancellationToken.None));

        await document.RunAsync();

        var events = 0;
        document.Results.CollectionChanged += (_, _) => events++;

        await document.SetResultsNestingLevelAsync(0);

        Assert.Equal(1, events);
    }

    [Fact]
    public async Task RawHtmlCopyIsCappedSoLargeOutputDoesNotStayResidentForever()
    {
        // 原始 HTML 是验收对照的第二份副本；不设上限时循环 Dump 会把同一份内容在内存里留两遍。
        var total = ArcDocument.MaxRawHtmlChunks + 20;
        var document = Create(
            QueryDoubles.Success("ok"),
            async sink =>
            {
                for (var index = 0; index < total; index++)
                {
                    await sink.WriteAsync(
                        new ResultChunk(
                            "q",
                            index,
                            ResultPayloadKind.Html,
                            "Dump",
                            null,
                            "<div class=\"lp-dump\">" + index.ToString(System.Globalization.CultureInfo.InvariantCulture) + "</div>",
                            null,
                            DateTimeOffset.UnixEpoch),
                        CancellationToken.None);
                }
            });

        await document.RunAsync();

        Assert.Equal(ArcDocument.MaxRawHtmlChunks, document.RawHtml.Count);
        // 保留的是最近一批：最旧的已被裁掉。
        Assert.DoesNotContain("<div class=\"lp-dump\">0</div>", document.RawHtml, StringComparer.Ordinal);
        Assert.Contains($"<div class=\"lp-dump\">{total - 1}</div>", document.RawHtml, StringComparer.Ordinal);
    }

    private static ArcDocument Create(CompileResult result, Func<IResultSink, Task> execute) =>
        new(
            new StubCompiler(result),
            new StubSessionFactory(execute),
            QueryDoubles.Options,
            // 测试里没有消息循环，回写直接在当前线程执行。
            post: action => action());

    private static ResultChunk Chunk(
        ResultPayloadKind kind,
        GridPayload? grid = null,
        ErrorPayload? error = null) => QueryDoubles.Chunk(kind, grid, error);
}
