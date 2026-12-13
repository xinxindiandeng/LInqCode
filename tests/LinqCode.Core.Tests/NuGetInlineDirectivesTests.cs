using System.Text.RegularExpressions;
using LinqCode.Core.Queries;
using Xunit;

namespace LinqCode.Core.Tests;

/// <summary>内联 <c>#r "nuget:…"</c>：解析成包引用、编译前剥成等长空格、保存时不写回头部。</summary>
public sealed class NuGetInlineDirectivesTests
{
    [Fact]
    public void ParseReadsNuGetDirectives()
    {
        const string code = "#r \"nuget:Newtonsoft.Json, 13.0.3\"\n#r \"nuget:Dapper@2.1.35\"\n1.Dump();";

        var packages = NuGetInlineDirectives.Parse(code);

        Assert.Equal(2, packages.Count);
        Assert.Equal("Newtonsoft.Json", packages[0].Id);
        Assert.Equal("13.0.3", packages[0].Version);
        Assert.Equal("Dapper", packages[1].Id);
        Assert.Equal("2.1.35", packages[1].Version);
    }

    /// <summary>剥离后必须与原文等长：行号、字符偏移、断点位置都靠这一点保持。</summary>
    [Fact]
    public void StripBlanksOnlyNuGetLinesAndKeepsOffsets()
    {
        const string code = "#r \"nuget:Dapper, 2.1.35\"\n#r \"Local.dll\"\nvar x = 1;";

        var stripped = NuGetInlineDirectives.Strip(code);

        Assert.Equal(code.Length, stripped.Length);
        Assert.DoesNotContain("nuget:", stripped, StringComparison.Ordinal);
        // 非 nuget 形式原样保留：语言服务要让用户看见 CS7011，再由编译入口给友好诊断。
        Assert.Contains("#r \"Local.dll\"", stripped, StringComparison.Ordinal);
        Assert.Contains("var x = 1;", stripped, StringComparison.Ordinal);
    }

    [Fact]
    public void TryFindUnsupportedPointsAtTheOffendingLine()
    {
        const string code = "#r \"nuget:Dapper, 2.1.35\"\n\n#r \"Local.dll\"\n1 + 1";

        Assert.True(NuGetInlineDirectives.TryFindUnsupported(code, out var line));
        Assert.Equal(3, line);
        Assert.False(NuGetInlineDirectives.TryFindUnsupported("#r \"nuget:Dapper\"\n1 + 1", out _));
        // #region 之类的预处理指令不能被当成 #r。
        Assert.False(NuGetInlineDirectives.TryFindUnsupported("#region x\n1 + 1", out _));
    }

    [Fact]
    public void DocumentMergesInlinePackagesWithoutTouchingTheHeader()
    {
        const string text = """
            <Query Kind="Statements">
              <NuGetReference>Humanizer, 2.14.1</NuGetReference>
            </Query>

            #r "nuget:Dapper, 2.1.35"
            #r "nuget:Humanizer, 1.0.0"
            1.Dump();
            """;

        var document = QueryDocument.Parse(text);

        Assert.Equal("2.1.35", Assert.Single(document.InlineNuGetReferences, r => r.Id == "Dapper").Version);
        // 同一个包以头部为准：内联的低版本不能覆盖头部声明。
        Assert.Equal("2.14.1", Assert.Single(document.EffectiveNuGetReferences, r => r.Id == "Humanizer").Version);
        // 保存时不能凭空多出 <NuGetReference>：正文里的写法保持原样。
        Assert.Single(Regex.Matches(document.ToFileText(), "<NuGetReference>"));
    }
}
