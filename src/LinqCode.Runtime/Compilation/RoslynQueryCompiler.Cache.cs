using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using LinqCode.Abstractions.Execution;
using LinqCode.Core.Queries;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Emit;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace LinqCode.Runtime.Compilation;

public sealed partial class RoslynQueryCompiler : IQueryCompiler
{
    // 缓存键：源路径归一 + 增量哈希。改一处不改另一处就会命中错条目。
    private static string NormalizeSourcePath(string? sourcePath) =>
        string.IsNullOrWhiteSpace(sourcePath) ? "query.linq" : sourcePath.Replace('\\', '/');

    private static string ComputeHash(
        QueryDocument document,
        CompileOptions options,
        GeneratedQuery generated,
        string sourcePath)
    {
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Append(sha, generated.IsScript ? "script" : "wrapper");
        Append(sha, generated.Source);
        Append(sha, document.ToFileText());
        Append(sha, string.Join("\n", options.Defines));
        Append(sha, string.Join("\n", options.AdditionalReferences));
        Append(sha, options.Optimize ? "release" : "debug");
        // 不同 .NET 版本的引用程序集会产生不同的编译结果，必须计入缓存键。
        Append(sha, options.RuntimeVersion ?? "auto");
        Append(sha, sourcePath);
        Append(sha, typeof(RoslynQueryCompiler).Assembly.GetName().Version?.ToString() ?? "0");
        foreach (var path in Directory.EnumerateFiles(AppContext.BaseDirectory, "LinqCode.Runtime.dll"))
        {
            Append(sha, File.GetLastWriteTimeUtc(path).Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        return Convert.ToHexStringLower(sha.GetHashAndReset().AsSpan(0, 8));
    }

    private static void Append(IncrementalHash hash, string value) =>
        hash.AppendData(Encoding.UTF8.GetBytes(value));
}
