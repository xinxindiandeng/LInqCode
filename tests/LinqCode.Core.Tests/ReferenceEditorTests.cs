using LinqCode.Core.Queries;
using Xunit;

namespace LinqCode.Core.Tests;

/// <summary>
/// 「引用与属性」的编辑模型：路径归一、命名空间写法校验、三份清单互斥关系、写回头部。
/// </summary>
public sealed class ReferenceEditorTests
{
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "lp-ref-root");

    [Fact]
    public void AbsolutePathInsideQueryDirectoryBecomesRelative()
    {
        var editor = new ReferenceEditor(new QueryHeader(), Root, _ => true);

        var added = editor.AddReference(Path.Combine(Root, "libs", "Foo.dll"));

        Assert.True(added);
        // 写成相对路径，文件换机器也能编译。
        Assert.Equal("libs/Foo.dll", editor.References.Single().Path);
    }

    [Fact]
    public void AbsolutePathOutsideQueryDirectoryStaysAbsolute()
    {
        var outside = Path.Combine(Path.GetTempPath(), "elsewhere", "Bar.dll");
        var editor = new ReferenceEditor(new QueryHeader(), Root, _ => true);

        editor.AddReference(outside);

        Assert.Equal(outside, editor.References.Single().Path);
    }

    [Fact]
    public void QuotedPathIsTrimmed()
    {
        var editor = new ReferenceEditor(new QueryHeader(), Root, _ => true);

        editor.AddReference("\"  libs/Baz.dll  \"");

        Assert.Equal("libs/Baz.dll", editor.References.Single().Path);
    }

    [Fact]
    public void DuplicateReferenceIsRejectedIgnoringCase()
    {
        var editor = new ReferenceEditor(new QueryHeader(), Root, _ => true);
        editor.AddReference("libs/Foo.dll");

        Assert.False(editor.AddReference("LIBS/foo.DLL"));
        Assert.Single(editor.References);
    }

    [Fact]
    public void MissingReferenceIsReportedButStillAdded()
    {
        var editor = new ReferenceEditor(new QueryHeader(), Root, _ => false);

        Assert.True(editor.AddReference("libs/Gone.dll"));
        Assert.False(editor.References.Single().Exists);
        Assert.Equal("libs/Gone.dll", editor.DescribeMissing());
    }

    [Theory]
    [InlineData("System.Text.Json", "System.Text.Json")]
    [InlineData("  System.Text.Json;  ", "System.Text.Json")]
    [InlineData("using System.Text.Json;", "System.Text.Json")]
    [InlineData("global::System.Text.Json", "System.Text.Json")]
    public void NamespaceInputIsNormalized(string input, string expected)
    {
        Assert.Equal(expected, ReferenceEditor.NormalizeNamespace(input));
    }

    [Theory]
    [InlineData("System..Json")]
    [InlineData("System.Text Json")]
    [InlineData("1System")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void InvalidNamespaceIsRejected(string? input)
    {
        Assert.Null(ReferenceEditor.NormalizeNamespace(input));
    }

    [Fact]
    public void AddingNamespaceRemovesItFromTheExclusionList()
    {
        var header = new QueryHeader();
        header.RemoveNamespaces.Add("System.Xml");
        var editor = new ReferenceEditor(header, Root, _ => true);

        Assert.True(editor.AddNamespace("System.Xml"));

        // 用户刚显式要它，还留在排除清单里就会「加了却不生效」。
        Assert.Contains("System.Xml", editor.Namespaces);
        Assert.Empty(editor.RemovedNamespaces);
    }

    [Fact]
    public void ExcludingNamespaceDropsTheImport()
    {
        var header = new QueryHeader();
        header.Namespaces.Add("System.Xml.Linq");
        var editor = new ReferenceEditor(header, Root, _ => true);

        Assert.True(editor.AddRemovedNamespace("System.Xml.Linq"));

        Assert.Empty(editor.Namespaces);
        Assert.Single(editor.RemovedNamespaces);
    }

    [Fact]
    public void ApplyWritesAllThreeListsBackToTheHeader()
    {
        var header = new QueryHeader();
        header.References.Add("old.dll");
        var editor = new ReferenceEditor(header, Root, _ => true);
        editor.AddReference("libs/New.dll");
        editor.AddNamespace("Newtonsoft.Json");
        editor.AddRemovedNamespace("System.IO");

        editor.ApplyTo(header);

        Assert.Contains("old.dll", header.References);
        Assert.Contains("libs/New.dll", header.References);
        Assert.Contains("Newtonsoft.Json", header.Namespaces);
        Assert.Contains("System.IO", header.RemoveNamespaces);
        // 其它属性不能被这次的写回碰掉。
        Assert.True(header.IncludeUncapsulator);
    }
}
