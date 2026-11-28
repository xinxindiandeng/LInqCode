using LinqCode.Abstractions.Execution;
using LinqCode.Abstractions.Results;
using LinqCode.Arc.Services.Documents;
using LinqCode.Arc.Services.Results;
using Xunit;

namespace LinqCode.Arc.Tests;

/// <summary>
/// 文档宿主：标签的增删、选中转移、会话释放，以及「结果过期」这类显示状态。
/// </summary>
/// <remarks>
/// 断言的都是纯逻辑，不碰 Avalonia：窗口只负责画，标签条点谁、关谁之后选中项落到哪里，
/// 必须能在没有界面进程的情况下验证——否则这类「关掉最后一个标签会怎样」的边界只能靠手点。
/// <para>
/// 宿主留在服务层（<see cref="ArcDocumentHost"/>），界面侧的 <c>ShellViewModel</c> 只是
/// 把「文档宿主 + 插件门面 + 资源管理器」摆在一起。所以这些用例连界面工程都不用引用。
/// </para>
/// </remarks>
public sealed class ArcDocumentHostTests
{
    [Fact]
    public void StartsWithSampleDocumentSelected()
    {
        var host = Create(out _);

        var document = Assert.Single(host.Documents);
        Assert.Equal("Query1.linq", document.Title);
        Assert.Equal(ArcDocument.SampleCode, document.Code);
        Assert.Same(document, host.SelectedDocument);
        Assert.True(document.IsSelected);
        Assert.Equal("1 个文档", host.DocumentCountText);
    }

    [Fact]
    public void NewDocumentAppendsBlankDocumentAndMovesSelection()
    {
        var host = Create(out _);
        var first = host.Documents[0];

        var second = host.NewDocument();

        Assert.Equal(2, host.Documents.Count);
        Assert.Same(second, host.SelectedDocument);
        Assert.False(first.IsSelected);
        Assert.True(second.IsSelected);
        // 新标签给一段提示而不是示例代码：否则每个新标签都跑一遍订单示例，看着像没新建。
        Assert.Equal(ArcDocument.BlankCode, second.Code);
        Assert.Equal("Query2.linq", second.Title);
    }

    [Fact]
    public async Task TitlesKeepCountingUpEvenAfterCloses()
    {
        var host = Create(out _);

        var second = host.NewDocument();
        Assert.Equal("Query2.linq", second.Title);

        // 序号只增不减：关掉 Query2 再新建仍是 Query3，否则两个标签会抢同一个名字，
        // 将来接保存时就成了「存到哪个文件」的隐患。
        await host.CloseAsync(second);
        var third = host.NewDocument();

        Assert.Equal("Query3.linq", third.Title);
        Assert.Equal(2, host.Documents.Count);
        Assert.Equal("2 个文档", host.DocumentCountText);
    }

    [Fact]
    public async Task ClosingSelectedDocumentSelectsTheOneAfterIt()
    {
        var host = Create(out _);
        var second = host.NewDocument();
        var third = host.NewDocument();
        host.Select(second);

        await host.CloseAsync(second);

        Assert.Equal(2, host.Documents.Count);
        Assert.DoesNotContain(second, host.Documents);
        Assert.Same(third, host.SelectedDocument);
    }

    [Fact]
    public async Task ClosingBackgroundDocumentKeepsCurrentSelection()
    {
        var host = Create(out _);
        var first = host.Documents[0];
        var third = host.NewDocument();
        host.Select(first);

        await host.CloseAsync(third);

        Assert.Same(first, host.SelectedDocument);
        Assert.True(first.IsSelected);
    }

    [Fact]
    public async Task ClosingLastDocumentLeavesAFreshBlankDocument()
    {
        var host = Create(out _);
        var first = host.Documents[0];

        await host.CloseAsync(first);

        var document = Assert.Single(host.Documents);
        Assert.NotSame(first, document);
        Assert.True(document.IsSelected);
        // 补上的是空白标签，不是把示例代码又端回来。
        Assert.Equal(ArcDocument.BlankCode, document.Code);
    }

    [Fact]
    public async Task ClosingDocumentDisposesItsSession()
    {
        var host = Create(out var sessions);
        var first = host.Documents[0];
        await first.RunAsync();
        var session = Assert.Single(sessions.Sessions);

        await host.CloseAsync(first);

        Assert.True(session.Disposed);
    }

    [Fact]
    public async Task DisposeAllReleasesEveryDocumentSession()
    {
        var host = Create(out var sessions);
        await host.Documents[0].RunAsync();
        var second = host.NewDocument();
        await second.RunAsync();

        await host.DisposeAllAsync();

        Assert.Equal(2, sessions.Sessions.Count);
        Assert.All(sessions.Sessions, session => Assert.True(session.Disposed));
    }

    [Fact]
    public void EveryDocumentSharesTheSameShellSettings()
    {
        var host = Create(out _);
        var second = host.NewDocument();

        host.Settings.WordWrap = !host.Settings.WordWrap;

        // 状态栏上的开关是「全局」的：每个文档各存一份的话，切换标签会看到开关自己跳回去。
        Assert.Same(host.Settings, second.Settings);
        Assert.Equal(host.Settings.WordWrap, second.Settings.WordWrap);
    }

    [Fact]
    public async Task EditingAfterRunMarksResultsAsStale()
    {
        var host = Create(out _);
        var document = host.Documents[0];

        await document.RunAsync();
        Assert.False(document.IsStale);
        Assert.Equal(document.Title, document.DisplayTitle);

        document.Code += Environment.NewLine + "// 又改了一行";

        Assert.True(document.IsStale);
        Assert.Equal($"{document.Title} *", document.DisplayTitle);

        // 重新跑一遍，结果重新对应到当前文本，星号得消失。
        await document.RunAsync();
        Assert.False(document.IsStale);
    }

    [Fact]
    public async Task CompileFailureMarksDocumentAsErrored()
    {
        var host = Create(out _, failCompile: true);
        var document = host.Documents[0];

        await document.RunAsync();

        Assert.True(document.HasError);
        Assert.Contains(document.Results, item => item is DiagnosticResult);
    }

    /// <summary>
    /// 装配宿主：编译器与会话工厂都用桩，回写同步执行（没有消息循环）。
    /// </summary>
    /// <remarks>
    /// 桩会话只是内存对象，用例结束不释放也不会残留句柄；需要断言「有没有释放」的用例
    /// 自己调 <see cref="ArcDocumentHost.DisposeAllAsync"/>，别在夹具里提前放掉。
    /// </remarks>
    private static ArcDocumentHost Create(out StubSessionFactory sessions, bool failCompile = false)
    {
        sessions = new StubSessionFactory(sink =>
            sink.WriteAsync(QueryDoubles.Chunk(ResultPayloadKind.Text), CancellationToken.None));

        var compiler = failCompile
            ? new StubCompiler(QueryDoubles.Failure(
                new DiagnosticInfo("CS1002", DiagnosticSeverity.Error, "应输入 ;", 1, 1, 1, 2)))
            : new StubCompiler(QueryDoubles.Success());

        return new ArcDocumentHost(
            compiler,
            sessions,
            QueryDoubles.Options,
            // 没有消息循环：回写直接在当前线程执行。
            post: action => action());
    }
}
