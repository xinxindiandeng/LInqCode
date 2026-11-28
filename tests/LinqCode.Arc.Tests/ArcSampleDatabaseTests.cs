using LinqCode.Abstractions.Schema;
using LinqCode.Arc.Services;
using LinqCode.Arc.Services.Connections;
using LinqCode.Arc.Services.Documents;
using LinqCode.Arc.Services.Platform;
using LinqCode.Arc.Services.Results;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace LinqCode.Arc.Tests;

/// <summary>内置示例库：连接、Schema 展开与 SQL 执行必须开箱可用。</summary>
public sealed class ArcSampleDatabaseTests
{
    [Fact]
    public async Task SampleConnectionExposesSchemaAndRunsSql()
    {
        var root = Path.Combine(Path.GetTempPath(), "lp-arc-sample-" + Guid.NewGuid().ToString("N"));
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

            var connections = provider.GetRequiredService<ArcConnectionService>();
            var connection = connections.FindByName(ArcConnectionService.SampleConnectionName);
            Assert.NotNull(connection);
            Assert.True(File.Exists(connections.SampleDatabasePath));

            var schema = provider.GetRequiredService<ArcSchemaService>();
            var roots = await schema.LoadRootNodesAsync(connection);
            Assert.NotEmpty(roots);

            var tables = new List<SchemaNode>();
            foreach (var child in await schema.LoadChildrenAsync(connection, roots[0]))
            {
                if (child.Kind is SchemaNodeKind.Table or SchemaNodeKind.View)
                {
                    tables.Add(child);
                }
                else if (child.Kind is SchemaNodeKind.Folder)
                {
                    tables.AddRange((await schema.LoadChildrenAsync(connection, child))
                        .Where(node => node.Kind is SchemaNodeKind.Table or SchemaNodeKind.View));
                }
            }

            Assert.Contains(tables, node => string.Equals(node.Name, "People", StringComparison.OrdinalIgnoreCase));
            Assert.Contains(tables, node => string.Equals(node.Name, "Orders", StringComparison.OrdinalIgnoreCase));

            var document = provider.GetRequiredService<ArcDocumentHost>()
                .NewDocument("SELECT * FROM People ORDER BY Id;");
            document.Language = "SQL";
            document.Connection = connection;
            await document.RunAsync();

            Assert.False(document.HasError);
            Assert.Contains(document.Results, result => result is GridResult);
        }
        finally
        {
            try
            {
                if (Directory.Exists(root))
                {
                    Directory.Delete(root, recursive: true);
                }
            }
            catch (IOException)
            {
                // 文件仍被驱动占用时留给系统清理。
            }
        }
    }
}
