using LinqCode.Core.Queries;
using Xunit;

namespace LinqCode.Core.Tests;

/// <summary>File-Based App（.NET 10 单文件应用）指令解析与剥离。</summary>
public sealed class FileBasedAppDirectivesTests
{
    private const string Sample = """
        #!/usr/bin/env dotnet
        #:package Newtonsoft.Json@13.0.3
        #:sdk Microsoft.NET.Sdk
        #:property Nullable=enable
        using System.Text;

        Console.WriteLine("hi");
        """;

    /// <summary>#:package 要变成查询头部的 NuGet 引用，无法映射的指令要留下警告。</summary>
    [Fact]
    public void ParseMapsPackageAndReportsUnsupportedDirectives()
    {
        var parsed = FileBasedAppDirectives.Parse(Sample);

        var package = Assert.Single(parsed.Packages);
        Assert.Equal("Newtonsoft.Json", package.Id);
        Assert.Equal("13.0.3", package.Version);
        Assert.Contains(parsed.Warnings, warning => warning.Contains("Nullable=enable", StringComparison.Ordinal));
        Assert.DoesNotContain(parsed.Warnings, warning => warning.Contains("Microsoft.NET.Sdk", StringComparison.Ordinal));
    }

    /// <summary>剥离后必须与原文等长、行数一致，否则断点与诊断会错位。</summary>
    [Fact]
    public void StripKeepsLengthAndLineCount()
    {
        var stripped = FileBasedAppDirectives.StripDirectives(Sample);

        Assert.Equal(Sample.Length, stripped.Length);
        Assert.Equal(CountLines(Sample), CountLines(stripped));
        Assert.DoesNotContain("#:package", stripped, StringComparison.Ordinal);
        Assert.DoesNotContain("#!", stripped, StringComparison.Ordinal);
        Assert.Contains("using System.Text;", stripped, StringComparison.Ordinal);
        Assert.Contains("Console.WriteLine(\"hi\");", stripped, StringComparison.Ordinal);
    }

    /// <summary>指令之后的 #: 行不算头部，不能被误删，也不能被误认成包引用。</summary>
    [Fact]
    public void DirectivesAfterCodeAreIgnored()
    {
        const string code = "Console.WriteLine(1);\n#:package Foo@1.0\n";

        var parsed = FileBasedAppDirectives.Parse(code);
        var stripped = FileBasedAppDirectives.StripDirectives(code);

        Assert.Empty(parsed.Packages);
        Assert.Equal(code, stripped);
    }

    /// <summary>C# 自己的预处理指令不能被当成 File-Based App 指令剥掉。</summary>
    [Fact]
    public void PreprocessorDirectivesSurvive()
    {
        const string code = "#nullable enable\n#if DEBUG\nvar x = 1;\n#endif\n";

        Assert.Equal(code, FileBasedAppDirectives.StripDirectives(code));
        Assert.Empty(FileBasedAppDirectives.Parse(code).Packages);
    }

    /// <summary>打开带指令的 .cs 文件即得到可运行的查询文档；保存时不能再额外写 XML 头部。</summary>
    [Fact]
    public void DocumentParsesDirectivesAndSavesWithoutHeader()
    {
        var document = QueryDocument.Parse(Sample);

        Assert.True(document.IsFileBasedApp);
        Assert.False(document.HadHeader);
        Assert.Equal("Newtonsoft.Json", Assert.Single(document.Header.NuGetReferences).Id);
        Assert.Equal(Sample, document.ToFileText());
    }

    /// <summary>普通 .linq 头部里的逗号写法不能被 @ 解析改坏。</summary>
    [Fact]
    public void CommaStyleReferenceStillWorks()
    {
        var reference = NuGetReference.Parse("Humanizer,2.14.1");

        Assert.Equal("Humanizer", reference.Id);
        Assert.Equal("2.14.1", reference.Version);
    }

    private static int CountLines(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n').Length;
}
