using System.IO;
using LinqCode.Arc.Diagnostics;
using Xunit;

namespace LinqCode.Arc.Tests;

/// <summary>
/// 崩溃兜底日志：格式可读、敏感值脱敏、确实落在指定目录。
/// </summary>
/// <remarks>
/// 这条链路只在「已经出问题」时才跑，不能被界面交互顺带覆盖，所以单独测。
/// 脱敏断言按「磁盘上不得出现明文」来写：只看返回字符串不够，落盘内容也要查。
/// </remarks>
public sealed class ArcExceptionLogTests
{
    [Fact]
    public void FormatRedactsSecretsAndUserPaths()
    {
        var exception = new InvalidOperationException(
            "connect failed: Password=hunter2;ApiKey=sk-abcdefgh12345678;Authorization: Bearer abcdefgh1234 "
            + "standalone sk-zyxwvu98765432 "
            + @"at C:\Users\Administrator\Projects\query.linq:12");

        var text = ArcExceptionLog.Format(exception, "test");

        Assert.Contains("[test]", text, StringComparison.Ordinal);
        Assert.Contains("InvalidOperationException", text, StringComparison.Ordinal);
        Assert.Contains("Password=***", text, StringComparison.Ordinal);
        Assert.Contains("ApiKey=***", text, StringComparison.Ordinal);
        Assert.Contains("sk-***", text, StringComparison.Ordinal);
        Assert.Contains("Bearer ***", text, StringComparison.Ordinal);
        Assert.Contains("%USERPROFILE%", text, StringComparison.Ordinal);
        Assert.DoesNotContain("hunter2", text, StringComparison.Ordinal);
        Assert.DoesNotContain("abcdefgh12345678", text, StringComparison.Ordinal);
        Assert.DoesNotContain("zyxwvu98765432", text, StringComparison.Ordinal);
        Assert.DoesNotContain(@"C:\Users\Administrator", text, StringComparison.Ordinal);
    }

    [Fact]
    public void WriteAppendsToChosenDirectoryWithRedactedContent()
    {
        var directory = Path.Combine(Path.GetTempPath(), "LinqCode.Arc.Tests", Guid.NewGuid().ToString("N"));
        try
        {
            ArcExceptionLog.Write(new InvalidOperationException("token=plain-text-secret"), "unit", directory);

            var path = Path.Combine(directory, "LinqCode.Arc-errors.log");
            Assert.True(File.Exists(path));
            Assert.Equal(path, ArcExceptionLog.CurrentLogPath);

            var content = File.ReadAllText(path);
            Assert.Contains("[unit]", content, StringComparison.Ordinal);
            Assert.Contains("token=***", content, StringComparison.Ordinal);
            Assert.DoesNotContain("plain-text-secret", content, StringComparison.Ordinal);
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }
}