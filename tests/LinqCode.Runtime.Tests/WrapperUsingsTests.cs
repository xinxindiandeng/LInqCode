using LinqCode.Core.Queries;
using LinqCode.Runtime.Compilation;
using Xunit;

namespace LinqCode.Runtime.Tests;

/// <summary>
/// 包装器的 using 头：默认清单 + 文件头 <c>&lt;Namespace&gt;</c>，再被 <c>&lt;RemoveNamespace&gt;</c> 挖掉。
/// </summary>
public sealed class WrapperUsingsTests
{
    [Fact]
    public void DefaultUsingsAreEmitted()
    {
        var usings = WrapperGenerator.BuildUsings(new QueryHeader());

        Assert.Contains("using System.Linq;", usings, StringComparison.Ordinal);
        Assert.Contains("using LinqCode.Runtime.Results;", usings, StringComparison.Ordinal);
    }

    [Fact]
    public void HeaderNamespaceIsImported()
    {
        var header = new QueryHeader();
        header.Namespaces.Add("Newtonsoft.Json");

        var usings = WrapperGenerator.BuildUsings(header);

        Assert.Contains("using Newtonsoft.Json;", usings, StringComparison.Ordinal);
    }

    [Fact]
    public void RemoveNamespaceDropsTheDefaultImport()
    {
        var header = new QueryHeader();
        header.RemoveNamespaces.Add("System.Xml");

        var usings = WrapperGenerator.BuildUsings(header);

        Assert.DoesNotContain("using System.Xml;", usings, StringComparison.Ordinal);
        // 前缀不是同一个命名空间：删 System.Xml 不能连带删掉 System.Xml.Linq。
        Assert.Contains("using System.Xml.Linq;", usings, StringComparison.Ordinal);
    }

    [Fact]
    public void RemoveNamespaceAlsoDropsAnExplicitImport()
    {
        var header = new QueryHeader();
        header.Namespaces.Add("System.Xml.XPath");
        header.RemoveNamespaces.Add("System.Xml.XPath");

        var usings = WrapperGenerator.BuildUsings(header);

        Assert.DoesNotContain("using System.Xml.XPath;", usings, StringComparison.Ordinal);
    }

    [Fact]
    public void DuplicateImportIsEmittedOnce()
    {
        var header = new QueryHeader();
        header.Namespaces.Add("System.Linq");

        var usings = WrapperGenerator.BuildUsings(header);

        // 重复的 using 会触发 CS0105；用户显式写的命名空间若与默认清单重合，只能留一条。
        Assert.Equal(1, CountOccurrences(usings, "using System.Linq;"));
    }

    [Fact]
    public void RelativeReferenceResolvesAgainstQueryDirectory()
    {
        var queryDirectory = Path.Combine(Path.GetTempPath(), "lp-query-dir");

        var resolved = ReferenceResolver.ResolveReferencePath("libs/foo.dll", queryDirectory);

        // 预检「引用是否存在」必须与真正解析同口径，否则相对路径会被误报为缺失。
        Assert.Equal(Path.GetFullPath(Path.Combine(queryDirectory, "libs/foo.dll")), resolved);
    }

    private static int CountOccurrences(string text, string value)
    {
        var count = 0;
        var index = 0;
        while ((index = text.IndexOf(value, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += value.Length;
        }

        return count;
    }
}
