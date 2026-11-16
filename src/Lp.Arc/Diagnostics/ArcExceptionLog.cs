using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Avalonia.Threading;

namespace Lp.Arc.Diagnostics;

/// <summary>
/// 未处理异常的兜底：先落盘，再决定是否继续。
/// </summary>
/// <remarks>
/// WinExe 没有控制台，界面线程一抛异常进程就没了，用户只能看到窗口消失。
/// 这里把三类入口都接上（域级、任务级、界面线程），日志写到可执行文件旁边，
/// 出问题时可以先看日志再复现，而不是靠猜。
/// <para>
/// 程序目录可能不可写（安装在 Program Files）：写失败时退到临时目录，
/// 并把最终路径记在 <see cref="CurrentLogPath"/> 上，界面可以原样展示给用户。
/// </para>
/// </remarks>
internal static partial class ArcExceptionLog
{
    private const string FileName = "Lp.Arc-errors.log";

    private static readonly object Gate = new();
    private static bool _installed;

    /// <summary>当前实际使用的日志路径；一次运行内只解析一次。</summary>
    internal static string? CurrentLogPath { get; private set; }

    internal static void Install()
    {
        lock (Gate)
        {
            if (_installed)
            {
                return;
            }

            _installed = true;
        }

        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            Write(e.ExceptionObject as Exception ?? new InvalidOperationException("未知的域级异常。"), "AppDomain");

        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Write(e.Exception, "TaskScheduler");
            // .NET 4.5 之后默认不会终止进程；显式观察掉，避免反复刷同一条日志。
            e.SetObserved();
        };

        Dispatcher.UIThread.UnhandledException += (_, e) =>
        {
            Write(e.Exception, "Dispatcher");
            // 已经落盘：让界面继续活着，用户还能保存代码；根因修复后这里不会再被触发。
            e.Handled = true;
        };
    }

    /// <summary>
    /// 记录一条异常。任何写日志本身的失败都必须吞掉——它不能再制造第二个异常。
    /// </summary>
    internal static void Write(Exception exception, string source) => Write(exception, source, null);

    internal static void Write(Exception exception, string source, string? directory)
    {
        try
        {
            var path = Path.Combine(ResolveDirectory(directory), FileName);
            var text = Format(exception, source);
            lock (Gate)
            {
                File.AppendAllText(path, text, new UTF8Encoding(false));
                CurrentLogPath = path;
            }
        }
        catch (Exception)
        {
            // 日志写不进去时没有第二处可退：至少别让异常处理器再抛。
        }
    }

    internal static string Format(Exception exception, string source)
    {
        ArgumentNullException.ThrowIfNull(exception);

        var builder = new StringBuilder(4096);
        builder.Append("==== ").Append(DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss.fff zzz", CultureInfo.InvariantCulture))
            .Append(" [").Append(source).Append("] ====").AppendLine();
        builder.Append("App: ").Append(typeof(App).Assembly.GetName().Version?.ToString() ?? "unknown").AppendLine();
        builder.Append("OS: ").Append(Environment.OSVersion.VersionString).AppendLine();
        builder.Append("Runtime: ").Append(Environment.Version.ToString()).AppendLine();
        builder.Append("Base: ").Append(AppContext.BaseDirectory).AppendLine();
        builder.AppendLine(exception.ToString());
        builder.AppendLine();
        return Redact(builder.ToString());
    }

    /// <summary>
    /// 与 <c>Lp.Diagnostics.Redaction.Redactor</c> 保持同一组规则：界面层不能引用诊断工程，
    /// 但「日志里不得出现明文密钥」这条底线不能因此松掉。
    /// </summary>
    internal static string Redact(string text)
    {
        var result = ConnectionSecretRegex().Replace(text, match => match.Groups["key"].Value + "***");
        result = ApiKeyRegex().Replace(result, "sk-***");
        result = BearerRegex().Replace(result, "Bearer ***");
        result = UserPathRegex().Replace(result, "%USERPROFILE%");
        return result;
    }

    private static string ResolveDirectory(string? directory)
    {
        var preferred = directory ?? AppContext.BaseDirectory;
        if (CanWrite(preferred))
        {
            return preferred;
        }

        var fallback = Path.Combine(Path.GetTempPath(), "Lp.Arc", "logs");
        Directory.CreateDirectory(fallback);
        return fallback;
    }

    private static bool CanWrite(string directory)
    {
        try
        {
            Directory.CreateDirectory(directory);
            var probe = Path.Combine(directory, $".write-{Guid.NewGuid():N}");
            using (var stream = new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose))
            {
                stream.WriteByte(0);
            }

            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    [GeneratedRegex(
        @"(?<key>\b(?:password|pwd|user\s*id|uid|api[_-]?key|token|secret)\s*=\s*)(?:""[^""]*""|'[^']*'|[^;,\s}]+)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ConnectionSecretRegex();

    [GeneratedRegex(@"\bsk-[A-Za-z0-9_\-]{8,}", RegexOptions.CultureInvariant)]
    private static partial Regex ApiKeyRegex();

    [GeneratedRegex(@"\bBearer\s+[A-Za-z0-9._\-]{8,}", RegexOptions.CultureInvariant)]
    private static partial Regex BearerRegex();

    [GeneratedRegex(@"[A-Za-z]:\\Users\\[^\\\s""']+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex UserPathRegex();
}