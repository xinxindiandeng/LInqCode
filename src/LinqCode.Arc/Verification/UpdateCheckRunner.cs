using System.IO;
using System.Reflection;
using System.Text;
using LinqCode.Arc.Services.Updates;
using LinqCode.Core.Updates;

namespace LinqCode.Arc.Verification;

/// <summary>
/// 校验一份更新清单，供发布门禁与手工排查使用（<c>--update-check &lt;manifest&gt;</c>）。
/// </summary>
/// <remarks>
/// 这个入口存在的意义是「让清单有消费者」：只由 PowerShell 生成、没人验证的清单，
/// 签名对不对、客户端认不认，都无从得知。发布脚本拿它当门禁的一条，篡改过的清单
/// 必须在这里失败。
/// </remarks>
internal static class UpdateCheckRunner
{
    /// <summary>清单可信。</summary>
    public const int PassExitCode = 0;

    /// <summary>清单缺少或任一校验失败。</summary>
    public const int FailExitCode = 1;

    /// <summary>参数用法错误。</summary>
    public const int UsageExitCode = 2;

    public static int Run(string[] args)
    {
        var manifestPath = ArgumentValue(args, "--update-check");
        if (manifestPath is null)
        {
            Console.Error.WriteLine(
                "用法：LinqCode.Arc --update-check <manifest.json> [--package <zip>] [--public-key <pem>] [--current <ver>] [--channel stable|beta] [--out <file>]");
            return UsageExitCode;
        }

        var current = ArgumentValue(args, "--current") ?? CurrentVersion();
        var channel = ArgumentValue(args, "--channel") ?? UpdateManifestReader.StableChannel;

        var report = ArcUpdateService
            .CheckAsync(
                manifestPath,
                ArgumentValue(args, "--package"),
                ArgumentValue(args, "--public-key"),
                current,
                channel)
            .GetAwaiter()
            .GetResult();

        var builder = new StringBuilder();
        builder.AppendLine($"更新检查：{Path.GetFullPath(manifestPath)}");
        builder.AppendLine($"本地版本：{current}；本地通道：{channel}");
        foreach (var step in report.Steps)
        {
            builder.AppendLine($"  {step}");
        }

        builder.AppendLine(report.IsValid ? "结论：PASS" : "结论：FAIL");

        var text = builder.ToString();
        var output = ArgumentValue(args, "--out");
        if (output is not null)
        {
            var directory = Path.GetDirectoryName(Path.GetFullPath(output));
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.WriteAllText(output, text, Encoding.UTF8);
        }

        Console.Out.Write(text);
        return report.IsValid ? PassExitCode : FailExitCode;
    }

    /// <summary>程序版本（<c>Directory.Build.props</c> 的 <c>Version</c>，已去掉 <c>+sha</c> 元数据）。</summary>
    internal static string CurrentVersion()
    {
        var assembly = typeof(UpdateCheckRunner).Assembly;
        var informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(informational))
        {
            return informational;
        }

        return assembly.GetName().Version?.ToString(3) ?? "0.0.0";
    }

    private static string? ArgumentValue(string[] args, string name)
    {
        var index = Array.IndexOf(args, name);
        return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
    }
}
