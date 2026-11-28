using LinqCode.Abstractions.Execution;
using LinqCode.Abstractions.Plugins;
using LinqCode.Arc.Services;
using LinqCode.Arc.Services.Documents;
using LinqCode.Arc.Services.Explorer;
using LinqCode.Arc.Services.Output;
using LinqCode.Arc.Services.Platform;
using LinqCode.Arc.Services.Plugins;
using LinqCode.Platform.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace LinqCode.Arc.Tests;

/// <summary>
/// 组合根：ui + 服务 + 插件 + 内核 的接线只写一处，而且不装界面也能跑起来。
/// </summary>
/// <remarks>
/// 这是分层是否真实的唯一硬证据：如果服务层偷偷依赖了 Avalonia，
/// 这个工程（<c>net10.0</c>，没有任何界面包）就编译不过；如果它没接上内核或插件，
/// <see cref="IQueryCompiler"/> / <see cref="IPluginManager"/> 就解析不出来。
/// <para>
/// 用例全部把磁盘写入关进临时目录（<c>appRoot</c>），免得跑一次测试就往用户配置目录里留东西。
/// </para>
/// </remarks>
public sealed class ArcCompositionTests
{
    [Fact]
    public async Task ResolvesTheWholeChainWithoutAnyUiAssembly()
    {
        var root = TempRoot();
        try
        {
            var platform = new ArcPlatformServices(appRoot: root);
            await using var provider = ArcComposition.Create(new ArcStartupOptions
            {
                Platform = platform,
                PluginsEnabled = false,
                CacheRoot = platform.Paths.CompileCacheDirectory,
                WorkingDirectory = root,
            });

            // 内核：编译器与会话工厂来自 LinqCode.Runtime。
            Assert.NotNull(provider.GetRequiredService<IQueryCompiler>());
            // 插件：宿主来自 LinqCode.PluginHost，门面是本层。
            Assert.NotNull(provider.GetRequiredService<IPluginManager>());
            Assert.NotNull(provider.GetRequiredService<ArcPluginService>());
            // 服务：文档宿主一建好就带一个示例文档，窗口一出来就能跑。
            var documents = provider.GetRequiredService<ArcDocumentHost>();
            Assert.Single(documents.Documents);
            Assert.True(documents.SelectedDocument!.IsSelected);
            // 语义与 NuGet：界面层只拿契约，实现都在 LinqCode.Runtime。
            Assert.NotNull(provider.GetRequiredService<LinqCode.Abstractions.Semantic.ISemanticService>());
            Assert.NotNull(provider.GetRequiredService<LinqCode.Abstractions.NuGet.IPackageRestorer>());
            // 平台：脚本目录必须来自契约，不能写死 %LOCALAPPDATA%。
            var explorer = provider.GetRequiredService<ArcExplorerService>();
            Assert.StartsWith(root, explorer.ScriptsRoot, StringComparison.Ordinal);
        }
        finally
        {
            DeleteQuietly(root);
        }
    }

    [Fact]
    public void PluginsDisabledStillYieldsAHostThatSaysSo()
    {
        var root = TempRoot();
        try
        {
            using var provider = ArcComposition.Create(new ArcStartupOptions
            {
                Platform = new ArcPlatformServices(appRoot: root),
                PluginsEnabled = false,
                CacheRoot = Path.Combine(root, "cache"),
                WorkingDirectory = root,
            });

            var plugins = provider.GetRequiredService<ArcPluginService>();

            // 关掉插件不是「不要宿主」，而是「宿主不加载」：界面照旧绑同一个门面，
            // 状态栏能说出理由，而不是一片空白。
            Assert.Empty(plugins.Commands);
            Assert.False(plugins.HasCommands);
            Assert.Equal("插件未加载", plugins.StatusText);
        }
        finally
        {
            DeleteQuietly(root);
        }
    }

    [Fact]
    public void StartupOptionsDefaultToInProcessExecution()
    {
        // LinqCode.Host.exe 还没随新前端发布：默认开进程隔离的话，新前端一跑就必然失败。
        var options = new ArcStartupOptions();

        Assert.False(options.UseProcessIsolation);
        Assert.True(options.PluginsEnabled);
        Assert.Null(options.Platform);
    }

    [Fact]
    public async Task SwitchingLanguageThenRunningLeavesOutputTabsUsable()
    {
        // 复现「先切语言再运行，切到表达式页就崩」的路径：三种语言各跑一次，
        // 每次运行后都把表达式/语法页切一遍——内容可以没有，但不能抛。
        var root = TempRoot();
        try
        {
            var platform = new ArcPlatformServices(appRoot: root);
            await using var provider = ArcComposition.Create(new ArcStartupOptions
            {
                Platform = platform,
                PluginsEnabled = false,
                CacheRoot = platform.Paths.CompileCacheDirectory,
                WorkingDirectory = root,
                Post = action => action(),
            });

            var document = provider.GetRequiredService<ArcDocumentHost>().NewDocument("Enumerable.Range(1, 3).Sum()");

            document.Language = "C# Expression";
            await document.RunAsync();
            await document.Output.SelectTabAsync(OutputTab.Expression);
            Assert.False(document.HasError);
            Assert.True(document.Output.HasExpressionText);
            Assert.Contains("InvocationExpression", document.Output.ExpressionText, StringComparison.Ordinal);

            document.Language = "C# Statement(s)";
            await document.RunAsync();
            await document.Output.SelectTabAsync(OutputTab.Expression);
            Assert.False(document.HasError);
            Assert.False(document.Output.HasExpressionText);

            document.Language = "SQL";
            await document.RunAsync();
            await document.Output.SelectTabAsync(OutputTab.Sql);
            Assert.True(document.Output.HasSqlText || document.Output.SqlHint.Length > 0);

            await document.Output.SelectTabAsync(OutputTab.Syntax);
            Assert.True(document.Output.Syntax.TotalRows > 0 || document.Output.Syntax.Hint.Length > 0);
        }
        finally
        {
            DeleteQuietly(root);
        }
    }

    private static string TempRoot() =>
        Path.Combine(Path.GetTempPath(), "lp-arc-composition-" + Guid.NewGuid().ToString("N"));

    /// <summary>临时目录清不掉不该让用例红：库会缓存清单文件，Windows 上偶有短暂占用。</summary>
    private static void DeleteQuietly(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch (IOException)
        {
            // 清理失败不影响断言结论：下次跑测试用的是另一个随机目录。
        }
        catch (UnauthorizedAccessException)
        {
            // 同上：只读的临时目录不该把用例判红。
        }
    }
}
