using System.IO.Compression;
using LinqCode.Cli;
using LinqCode.Cli.ArgParsing;
using LinqCode.Cli.Runner;
using LinqCode.Drivers.EFCore;
using LinqCode.Runtime.Compilation;
using LinqCode.Runtime.Execution;
using Xunit;

namespace LinqCode.Cli.Tests;

/// <summary>用 samples/示例库导出.zip 中的上游示例回归 M0–M4 兼容层（无该 zip 时自动跳过）。</summary>
public sealed class LibraryExampleTests : IDisposable
{
    private static readonly Lazy<string?> ExtractedLibrary = new(ExtractLibrary, isThreadSafe: true);

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "lp-library-run-" + Guid.NewGuid().ToString("N"));

    public LibraryExampleTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    [Theory]
    [InlineData("10 MyCustomApp Tutorial & Reference/5-minute induction/A simple query expression.linq")]
    [InlineData("10 MyCustomApp Tutorial & Reference/5-minute induction/Custom methods and types.linq")]
    [InlineData("10 MyCustomApp Tutorial & Reference/5-minute induction/Custom methods and types - C# Program mode.linq")]
    [InlineData("10 MyCustomApp Tutorial & Reference/5-minute induction/Multiple statements.linq")]
    [InlineData("10 MyCustomApp Tutorial & Reference/5-minute induction/The Big Dump.linq")]
    [InlineData("30 C# in a Nutshell (sampler)/Chapter 8 - LINQ Queries/Deferred Execution/Captured Variables.linq")]
    [InlineData("30 C# in a Nutshell (sampler)/Chapter 8 - LINQ Queries/Building Query Expressions/Building an Expression Tree.linq")]
    [InlineData("30 C# in a Nutshell (sampler)/Chapter 8 - LINQ Queries/Building Query Expressions/Examining an Expression Tree.linq")]
    [InlineData("30 C# in a Nutshell (sampler)/Chapter 10 - LINQ to XML/X-DOM Overview/Getting Started.linq")]
    [InlineData("30 C# in a Nutshell (sampler)/Chapter 10 - LINQ to XML/Instantiating an X-DOM/Functional Construction.linq")]
    [InlineData("30 C# in a Nutshell (sampler)/Chapter 10 - LINQ to XML/Navigating and Querying/Querying Elements.linq")]
    [InlineData("30 C# in a Nutshell (sampler)/Chapter 10 - LINQ to XML/Working with Values/Getting Values.linq")]
    [InlineData("30 C# in a Nutshell (sampler)/Chapter 9 - LINQ Operators/Projecting - SelectMany/Outer Range Variables.linq")]
    [InlineData("30 C# in a Nutshell (sampler)/Chapter 25 - Regular Expressions/Regular Expression Basics/Alternators.linq")]
    [InlineData("30 C# in a Nutshell (sampler)/Chapter 25 - Regular Expressions/Groups/Named Groups.linq")]
    [InlineData("30 C# in a Nutshell (sampler)/Chapter 25 - Regular Expressions/Regex Cookbook/Word Count.linq")]
    [InlineData("20 What's New in C#/What's New in C# 8/async streams.linq")]
    [InlineData("20 What's New in C#/What's New in C# 9/Miscellaneous features/Module initializers.linq")]
    [InlineData("20 What's New in C#/What's New in C# 9/Top-level statements/Top-level statements - using directives.linq")]
    [InlineData("20 What's New in C#/What's New in C# 9/Niche features/Function pointers.linq")]
    [InlineData("20 What's New in C#/What's new in C# 11/UTF-8 string literals.linq")]
    [InlineData("20 What's New in C#/What's new in C# 11/File-local types.linq")]
    [InlineData("20 What's New in C#/What's new in C# 13/ref and unsafe in iterators and async methods.linq")]
    public async Task CompatibleLibraryExampleRuns(string relativePath)
    {
        var libraryRoot = ExtractedLibrary.Value;
        if (libraryRoot is null)
        {
            return;
        }

        var file = Path.Combine(libraryRoot, relativePath);
        Assert.True(File.Exists(file), $"示例库缺少文件：{relativePath}");

        var stdout = new StringWriter();
        var stderr = new StringWriter();
        using var app = new LprunApp(
            new RoslynQueryCompiler(),
            new QuerySessionFactory(connectionFactory: EfCoreDrivers.CreateConnectionFactory()),
            packageRestorer: null,
            Path.Combine(_dir, "connections.json"));

        var parsed = ArgParser.Parse(["-format=json", "-noinfo", file]);
        Assert.NotNull(parsed.Args);

        var exit = await app.RunAsync(parsed.Args!, stdout, stderr, CancellationToken.None);

        Assert.True(exit == ExitCodes.Success, $"{relativePath} 退出码 {exit}: {stderr}");
        Assert.NotEmpty(stdout.ToString());
    }

    private static string? ExtractLibrary()
    {
        var zip = Path.Combine(FindRepositoryRoot(), "samples", "示例库导出.zip");
        if (!File.Exists(zip))
        {
            return null;
        }

        var stamp = $"{new FileInfo(zip).Length}-{File.GetLastWriteTimeUtc(zip).Ticks}";
        var target = Path.Combine(Path.GetTempPath(), "lp-library-" + stamp);
        if (!Directory.Exists(target))
        {
            ZipFile.ExtractToDirectory(zip, target);
        }

        return target;
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "LinqCode.sln")))
        {
            directory = directory.Parent;
        }

        Assert.NotNull(directory);
        return directory!.FullName;
    }
}
