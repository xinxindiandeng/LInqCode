using LinqCode.Core.Queries;
using LinqCode.Core.Text;
using LinqCode.Core.Tools;
using Xunit;

namespace LinqCode.Core.Tests;

/// <summary>执行与脚本工具的三个纯函数助手：基准包裹、XUnit 头部补齐、ILSpy 探测。</summary>
public sealed class ExecutionToolsTests
{
    [Fact]
    public void WrapIndentsSelectionWithDefaultIterations() =>
        Assert.Equal(
            "Util.Benchmark(() =>\n{\n    var x = 1;\n    var y = 2;\n}, 1000).Dump();",
            BenchmarkCode.Wrap("var x = 1;\r\nvar y = 2;"));

    [Fact]
    public void WrapReturnsEmptyForBlankSelection() =>
        Assert.Equal(string.Empty, BenchmarkCode.Wrap("  \n\t "));

    [Fact]
    public void WrapKeepsCustomIterations() =>
        Assert.Contains("}, 25).Dump();", BenchmarkCode.Wrap("a();", 25), StringComparison.Ordinal);

    [Fact]
    public void EnableAddsXunitReferenceAndNamespaceOnlyOnce()
    {
        var header = new QueryHeader();

        Assert.True(XunitSupport.Enable(header));
        Assert.False(XunitSupport.Enable(header));
        Assert.Contains(header.NuGetReferences, reference => reference.Id == XunitSupport.PackageId);
        Assert.Contains(XunitSupport.Namespace, header.Namespaces);
    }

    [Fact]
    public void FindInDirectoriesSkipsBlankEntriesAndReturnsFirstHit()
    {
        var directory = Path.Combine(Path.GetTempPath(), "lp-ilspy-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var executable = Path.Combine(directory, "ILSpy.exe");
            File.WriteAllText(executable, string.Empty);

            Assert.Equal(executable, ILSpyLocator.FindInDirectories("ILSpy.exe", ["", "  ", directory]));
            Assert.Null(ILSpyLocator.FindInDirectories("ILSpy.exe", [Path.Combine(directory, "missing")]));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void MyExtensionsTemplateLivesUnderScriptsFolderAndCanBeDisabled()
    {
        Assert.EndsWith(
            Path.Combine("LINQPad Scripts", MyExtensionsPaths.FileName),
            MyExtensionsPaths.FilePath,
            StringComparison.Ordinal);
        // 模板正文必须提示「怎么关掉」，否则用户遇到冲突时无从下手。
        Assert.Contains("DisableMyExtensions", MyExtensionsPaths.Template, StringComparison.Ordinal);
    }
}
