using System.Reflection;

namespace LinqCode.Diagnostics.ErrorReporting;

/// <summary>
/// 异常归一化：把包装层剥掉、把机器相关的绝对路径换成占位符。
/// 同一故障在不同层上报时如果带不同的包装层或不同的临时目录，指纹会不同、去重失效。
/// </summary>
public static class ErrorNormalizer
{
    private static readonly (string Path, string Token)[] PathTokens = BuildPathTokens();

    /// <summary>剥掉 AggregateException 外壳与反射调用的 TargetInvocationException。</summary>
    public static Exception Unwrap(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        while (true)
        {
            switch (exception)
            {
                case AggregateException { InnerExceptions.Count: > 0 } aggregate:
                    exception = aggregate.InnerExceptions[0];
                    continue;
                case TargetInvocationException { InnerException: { } inner }:
                    exception = inner;
                    continue;
                default:
                    return exception;
            }
        }
    }

    /// <summary>把用户目录、应用目录、临时目录替换为稳定占位符（长路径优先）。</summary>
    public static string NormalizePaths(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        var value = text;
        foreach (var (path, token) in PathTokens)
        {
            if (value.Contains(path, StringComparison.OrdinalIgnoreCase))
            {
                value = value.Replace(path, token, StringComparison.OrdinalIgnoreCase);
            }
        }

        return value;
    }

    private static (string Path, string Token)[] BuildPathTokens()
    {
        var tokens = new List<(string, string)>();

        void Add(string? path, string token)
        {
            if (string.IsNullOrWhiteSpace(path) || path.Length < 4)
            {
                return;
            }

            // 末尾反斜杠会让替换结果多出一个分隔符（"%USERPROFILE%\foo" 变成 "%USERPROFILE%\\foo"）。
            tokens.Add((path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), token));
        }

        Add(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "%USERPROFILE%");
        Add(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "%LOCALAPPDATA%");
        Add(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "%APPDATA%");
        Add(Path.GetTempPath(), "%TEMP%");
        Add(AppContext.BaseDirectory, "%APP%");
        Add(Environment.CurrentDirectory, "%CWD%");

        // 长路径优先，否则 "%APP%" 会先吃掉 "%APP%\sub"。
        return tokens
            .DistinctBy(item => item.Item1, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(item => item.Item1.Length)
            .ToArray();
    }
}
