using LinqCode.Abstractions.Plugins;
using LinqCode.Arc.Services.Documents;
using LinqCode.Arc.Services.Plugins;
using Xunit;

namespace LinqCode.Arc.Tests;

/// <summary>
/// 插件门面：命令表 → 菜单项、加载失败不炸前端、插件写回的文本落到当前文档。
/// </summary>
/// <remarks>
/// 这三件事是插件链路上唯一「界面能看见」的部分，也最容易悄悄坏掉：
/// 菜单还是旧命令（点了没反应）、插件目录里一个坏清单让前端起不来、
/// 插件把脚本改成了别的东西而用户看不见。用桩宿主把每条都钉死。
/// </remarks>
public sealed class ArcPluginServiceTests
{
    [Fact]
    public void ConstructorDoesNotScanAnything()
    {
        var manager = new StubPluginManager();

        var service = new ArcPluginService(manager);

        // 构造期不扫目录：否则主窗口还没出来就去碰磁盘，慢且可能弹权限。
        Assert.Empty(service.Commands);
        Assert.False(service.HasCommands);
        Assert.Equal("插件未加载", service.StatusText);
    }

    [Fact]
    public async Task LoadAsyncTurnsCommandTableIntoMenuItems()
    {
        var manager = new StubPluginManager();
        manager.AddPlugin("demo");
        manager.AddCommand("demo.hello", "Plugin.Demo.Hello", "打个招呼");
        // 没有字面名称时退回本地化键；键在宿主资源里找不到也得显示点什么，不能空着。
        manager.AddCommand("demo.plain", "Plugin.Demo.Plain");
        manager.Report = new PluginLoadReport([
            new PluginLoadResult("demo", Success: true, PluginState.Active, ErrorCode: null, ErrorMessage: null),
        ]);
        var service = new ArcPluginService(manager);

        var loaded = await service.LoadAsync(CancellationToken.None);

        Assert.Equal(1, loaded);
        Assert.Equal(2, service.Commands.Count);
        Assert.Equal("打个招呼", service.Commands[0].Text);
        Assert.Equal("Plugin.Demo.Plain", service.Commands[1].Text);
        Assert.True(service.HasCommands);
        Assert.Contains("插件 1 个", service.StatusText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task HostChangeRefreshesTheMenu()
    {
        var manager = new StubPluginManager();
        manager.AddCommand("demo.one", "Plugin.Demo.One", "一");
        var service = new ArcPluginService(manager);
        await service.LoadAsync(CancellationToken.None);
        Assert.Single(service.Commands);

        // 用户禁用插件：宿主换了命令表并广播，菜单必须立刻少一项。
        manager.AddCommand("demo.two", "Plugin.Demo.Two", "二");
        manager.RaiseChanged();

        Assert.Equal(2, service.Commands.Count);
        Assert.Equal("二", service.Commands[1].Text);
    }

    [Fact]
    public async Task UnavailableCommandStaysInMenuButCannotRun()
    {
        var manager = new StubPluginManager();
        manager.AddCommand("demo.broken", "Plugin.Demo.Broken", "坏插件", isAvailable: false);
        var service = new ArcPluginService(manager);

        await service.LoadAsync(CancellationToken.None);

        // 仍显示（用户得知道它存在），只是置灰——直接消失会像是「插件丢了」。
        var command = Assert.Single(service.Commands);
        Assert.False(command.CanRun);
    }

    [Fact]
    public async Task LoadFailureIsReportedInsteadOfThrown()
    {
        var manager = new StubPluginManager
        {
            LoadFailure = new InvalidOperationException("清单损坏"),
        };
        var service = new ArcPluginService(manager);

        var loaded = await service.LoadAsync(CancellationToken.None);

        // 插件坏了不该让整个前端起不来：吞掉异常，把原因写在状态栏。
        Assert.Equal(0, loaded);
        Assert.Contains("清单损坏", service.StatusText, StringComparison.Ordinal);
        Assert.False(service.IsLoading);
    }

    [Fact]
    public async Task ExecuteAsyncLetsPluginRewriteTheCurrentScript()
    {
        var manager = new StubPluginManager();
        manager.AddCommand("demo.wrap", "Plugin.Demo.Wrap", "包一层");
        var service = new ArcPluginService(manager);
        var document = NewDocument();

        await service.ExecuteAsync("demo.wrap", document, CancellationToken.None);

        Assert.Equal("demo.wrap", manager.LastCommandId);
        // 插件拿到的是快照，不是界面对象：它只能通过宿主给的替换入口改文本。
        Assert.Equal(document.Code, manager.LastInvocation!.CurrentScriptText);

        await manager.LastInvocation.ReplaceScriptTextAsync("// 插件写入", CancellationToken.None);
        Assert.Equal("// 插件写入", document.Code);
    }

    [Fact]
    public async Task ExecuteAsyncWithoutDocumentStillInvokesThePlugin()
    {
        var manager = new StubPluginManager();
        var service = new ArcPluginService(manager);

        // 没有选中标签时插件仍可能做与脚本无关的事（比如打开设置），不能拦。
        await service.ExecuteAsync("demo.settings", document: null, CancellationToken.None);

        Assert.Null(manager.LastInvocation!.CurrentScriptText);
        await manager.LastInvocation.ReplaceScriptTextAsync("不该落到任何地方", CancellationToken.None);
    }

    private static ArcDocument NewDocument() =>
        new(new StubCompiler(QueryDoubles.Success()), new StubSessionFactory(_ => Task.CompletedTask),
            QueryDoubles.Options, post: action => action());
}
