using LinqCode.Core.Queries;
using Xunit;

namespace LinqCode.Core.Tests;

/// <summary>
/// 文件头引用合成：三个来源（路径 / GAC 全名 / 外部还原）要按固定顺序去重，
/// 解析不了的必须原样留下（交给缺失诊断报名字），不能悄悄消失。
/// </summary>
public sealed class HeaderReferencesTests
{
    [Fact]
    public void ComposeKeepsHeaderOrderAndAppendsExtras()
    {
        var header = new QueryHeader();
        header.References.Add("libs/a.dll");
        header.References.Add(@"C:\libs\b.dll");

        var list = HeaderReferences.Compose(header, ["nuget/c.dll"], probePaths: []);

        Assert.Equal(["libs/a.dll", @"C:\libs\b.dll", "nuget/c.dll"], list);
    }

    [Fact]
    public void ComposeDropsDuplicatesIgnoringCase()
    {
        var header = new QueryHeader();
        header.References.Add("libs/A.dll");
        header.References.Add("LIBS/a.DLL");

        var list = HeaderReferences.Compose(header, ["libs/a.dll"], probePaths: []);

        // 同一条引用从三个来源进来只能留一条：重复引用会让编译器报 CS1704（同一简单名两个程序集）。
        Assert.Single(list);
    }

    [Fact]
    public void ComposeExpandsGacFullNameToProbedFile()
    {
        var header = new QueryHeader();
        header.GacReferences.Add("Newtonsoft.Json, Version=13.0.0.0, Culture=neutral, PublicKeyToken=30ad4fe6b2a6aeed");

        // 探测路径按平台拼：实现用 Path.GetFileNameWithoutExtension 取简单名。
        // 写死 "C:\dotnet\Shared\Newtonsoft.Json.dll" 在 Linux 上整串都会被当成文件名
        // （'\' 在那边不是分隔符），于是简单名永远匹配不上，测试必红——而生产路径来自
        // 文件系统枚举，一定是平台形态。错的只是测试的构造方式。
        var hit = Path.Combine(AppContext.BaseDirectory, "Newtonsoft.Json.dll");
        var miss = Path.Combine(AppContext.BaseDirectory, "System.Web.dll");

        var list = HeaderReferences.Compose(header, probePaths: [hit, miss]);

        Assert.Equal([hit], list);
    }

    [Fact]
    public void ComposeKeepsUnresolvableGacReferenceAsIs()
    {
        var header = new QueryHeader();
        header.GacReferences.Add("System.Web, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b03f5f7f11d50a3a");

        var list = HeaderReferences.Compose(
            header,
            probePaths: [Path.Combine(AppContext.BaseDirectory, "System.Runtime.dll")]);

        // .NET Core 上没有 GAC：找不到就把全名留着，让「缺少引用」诊断指名到姓。
        Assert.Equal(["System.Web, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b03f5f7f11d50a3a"], list);
    }

    [Fact]
    public void ComposeSkipsBlankAndPlaceholderEntries()
    {
        var header = new QueryHeader();
        header.References.Add("  ");
        header.References.Add("<%Reference%>");

        Assert.Empty(HeaderReferences.Compose(header, probePaths: []));
    }

    [Theory]
    [InlineData("System.Web, Version=4.0.0.0, Culture=neutral", "System.Web")]
    [InlineData("System.Web", "System.Web")]
    [InlineData("  Foo.Bar , Version=1.0.0.0", "Foo.Bar")]
    public void SimpleNameTakesThePartBeforeTheComma(string fullName, string expected)
    {
        Assert.Equal(expected, HeaderReferences.SimpleName(fullName));
    }
}
