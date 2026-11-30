using LINQPad;
using LinqCode.Arc.Services.Documents;
using LinqCode.Runtime.QueryFiles;
using Xunit;

namespace LinqCode.Arc.Tests;

/// <summary>文件打开 / 保存 / 另存为 / 重载 / 最近列表，以及脏标记与关闭确认。</summary>
public sealed class ArcFileDocumentTests
{
    [Fact]
    public void OpeningFileCreatesCleanDocumentWithPathAndTitle()
    {
        var root = TempRoot();
        try
        {
            var path = WriteQuery(root, "orders.linq", "var x = 1;\nx.Dump();");
            var host = CreateHost(root);

            var document = host.OpenFile(path);

            Assert.Equal(Path.GetFullPath(path), document.FilePath);
            Assert.Equal("orders.linq", document.Title);
            Assert.False(document.IsDirty);
            Assert.Contains("x.Dump()", document.Code, StringComparison.Ordinal);
            Assert.Equal("orders.linq", document.DisplayTitle);
        }
        finally
        {
            DeleteQuietly(root);
        }
    }

    [Fact]
    public void EditingMarksDirtyAndSavingClearsIt()
    {
        var root = TempRoot();
        try
        {
            var path = WriteQuery(root, "orders.linq", "var x = 1;");
            var host = CreateHost(root);
            var document = host.OpenFile(path);

            document.Code = "var x = 2;";

            Assert.True(document.IsDirty);
            Assert.EndsWith(" *", document.DisplayTitle, StringComparison.Ordinal);

            host.SaveFile(document);

            Assert.False(document.IsDirty);
            Assert.Equal("orders.linq", document.DisplayTitle);
            Assert.Contains("var x = 2;", File.ReadAllText(path), StringComparison.Ordinal);
        }
        finally
        {
            DeleteQuietly(root);
        }
    }

    [Fact]
    public void SaveAsAppendsLinqExtensionAndAddsRecentFile()
    {
        var root = TempRoot();
        try
        {
            var host = CreateHost(root);
            var document = host.NewDocument("var y = 3;");

            var target = Path.Combine(root, "saved");
            host.SaveFileAs(document, target);

            var savedPath = target + ".linq";
            Assert.True(File.Exists(savedPath));
            Assert.Equal(Path.GetFullPath(savedPath), document.FilePath);
            Assert.Equal("saved.linq", document.Title);
            Assert.Contains(savedPath, host.RecentFiles, StringComparer.OrdinalIgnoreCase);
        }
        finally
        {
            DeleteQuietly(root);
        }
    }

    [Fact]
    public void ReopenSelectsExistingTabInsteadOfDuplicating()
    {
        var root = TempRoot();
        try
        {
            var path = WriteQuery(root, "orders.linq", "var x = 1;");
            var host = CreateHost(root);
            var first = host.OpenFile(path);
            host.NewDocument();

            var reopened = host.OpenFile(path);

            Assert.Same(first, reopened);
            Assert.Same(first, host.SelectedDocument);
            // 开局示例 + 打开的文件 + 新建的空白标签；再次打开同一路径不再增加。
            Assert.Equal(3, host.Documents.Count);
        }
        finally
        {
            DeleteQuietly(root);
        }
    }

    [Fact]
    public void RevertDiscardsEditsAndReloadsDiskContent()
    {
        var root = TempRoot();
        try
        {
            var path = WriteQuery(root, "orders.linq", "var x = 1;");
            var host = CreateHost(root);
            var document = host.OpenFile(path);
            document.Code = "var x = 999;";

            host.RevertFile(document);

            Assert.Contains("var x = 1;", document.Code, StringComparison.Ordinal);
            Assert.False(document.IsDirty);
        }
        finally
        {
            DeleteQuietly(root);
        }
    }

    [Fact]
    public async Task ConfirmCloseCanCancelClosingDirtyDocument()
    {
        var root = TempRoot();
        try
        {
            var host = CreateHost(root);
            var document = host.NewDocument("var y = 3;");
            document.Code = "var y = 4;";
            host.ConfirmClose = _ => Task.FromResult(false);

            await host.CloseAsync(document);

            Assert.Contains(document, host.Documents);
        }
        finally
        {
            DeleteQuietly(root);
        }
    }

    [Fact]
    public void OpenedFileKeepsHeaderOutOfEditorButRoundTripsItOnSave()
    {
        var root = TempRoot();
        try
        {
            var path = Path.Combine(root, "sample.linq");
            File.WriteAllText(path, "<Query Kind=\"Statements\">\n  <Name>示例</Name>\n</Query>\n\nawait Task.Delay(1);");
            var host = CreateHost(root);

            var document = host.OpenFile(path);

            // 编辑器只显示代码正文，XML 头部不进编辑器；语言判定仍来自文件头。
            Assert.DoesNotContain("<Query", document.Code, StringComparison.Ordinal);
            Assert.Contains("await Task.Delay(1);", document.Code, StringComparison.Ordinal);
            Assert.Equal(LinqCode.Core.Queries.QueryKind.Statements, document.Kind);

            host.SaveFile(document);

            // 保存把原头部原样写回磁盘，头部信息不丢。
            var saved = File.ReadAllText(path);
            Assert.StartsWith("<Query Kind=\"Statements\">", saved, StringComparison.Ordinal);
            Assert.Contains("await Task.Delay(1);", saved, StringComparison.Ordinal);
        }
        finally
        {
            DeleteQuietly(root);
        }
    }

    private static ArcDocumentHost CreateHost(string root)
    {
        var sessions = new StubSessionFactory(_ => Task.CompletedTask);
        return new ArcDocumentHost(
            new StubCompiler(QueryDoubles.Success()),
            sessions,
            QueryDoubles.Options,
            post: action => action(),
            files: new QueryFileService(Path.Combine(root, "recent-files.json")));
    }

    private static string WriteQuery(string root, string name, string code)
    {
        var path = Path.Combine(root, name);
        File.WriteAllText(path, code);
        return path;
    }

    private static string TempRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), "lp-arc-files-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return root;
    }

    private static void DeleteQuietly(string root)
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
        }
    }
}
