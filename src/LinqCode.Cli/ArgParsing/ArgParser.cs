using LinqCode.Core.Queries;

namespace LinqCode.Cli.ArgParsing;

public enum OutputFormat
{
    Text,
    Json,
    Csv,
}

/// <summary>已解析的 lprun 命令行。</summary>
public sealed record CliArgs(
    string ScriptPath,
    QueryKind? Language,
    string? ConnectionName,
    OutputFormat Format,
    bool Warn,
    bool CompileOnly,
    bool RefreshNuGet,
    bool NoInfo,
    bool Optimize,
    bool Recompile,
    IReadOnlyList<string> ScriptArgs);

public sealed record ArgParseResult(CliArgs? Args, string? Error, bool ShowHelp)
{
    public static ArgParseResult Help() => new(null, null, ShowHelp: true);

    public static ArgParseResult Fail(string error) => new(null, error, ShowHelp: false);
}

/// <summary>解析 lprun 参数；选项不区分大小写，脚本后的参数原样透传。</summary>
public static class ArgParser
{
    /// <summary>用法文本下沉内核，供 CLI 与两端「帮助 → 命令行帮助」共用。</summary>
    public const string UsageText = LinqCode.Core.Help.CommandLineHelp.UsageText;

    /// <summary>
    /// 已实现的选项名（不含前缀与内联值）。
    /// </summary>
    /// <remarks>
    /// 与下面 <c>switch</c> 里的分支是同一份语义，但用途不同：这里用于「选项出现在脚本之后」
    /// 的判定 —— 那次解析已经越过脚本路径，不能再走 switch（值已经被当成脚本参数了）。
    /// 新增选项时两处都要改，<c>ArgParserTests</c> 里有对应用例。
    /// </remarks>
    private static readonly HashSet<string> OptionNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "h", "help", "?", "lang", "cx", "cxname", "format",
        "warn", "compile", "compileonly", "nunuget", "noinfo", "optimize", "recompile",
    };

    public static ArgParseResult Parse(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);

        string? script = null;
        QueryKind? language = null;
        string? connection = null;
        var format = OutputFormat.Text;
        var warn = false;
        var compile = false;
        var refreshNuGet = false;
        var noInfo = false;
        var optimize = false;
        var recompile = false;
        var scriptArgs = new List<string>();

        for (var index = 0; index < args.Length; index++)
        {
            var argument = args[index];
            if (script is not null)
            {
                // 选项写在脚本之后会被原样传给脚本（Main 收到 "-cx=…"），用户看到的是
                // 「连接没生效」而不是任何错误。这里把「明显是选项」的情况直接报出来：
                // 要传以 - 开头的脚本参数，用 -- 之后的写法或换个名字。
                if (IsOption(argument) && OptionNames.Contains(Split(argument).Name))
                {
                    return ArgParseResult.Fail(
                        $"选项 {argument} 写在了脚本路径之后：选项必须写在脚本之前，脚本之后的参数会原样传给脚本。");
                }

                scriptArgs.Add(argument);
                continue;
            }

            if (!IsOption(argument))
            {
                script = argument;
                continue;
            }

            var (name, inlineValue) = Split(argument);
            switch (name.ToLowerInvariant())
            {
                case "h" or "help" or "?":
                    return ArgParseResult.Help();
                case "lang":
                    {
                        var value = inlineValue ?? TakeValue(args, ref index, "-lang");
                        if (value is null)
                        {
                            return ArgParseResult.Fail("-lang 需要一个值，例如 -lang=statements。");
                        }

                        if (!TryParseLanguage(value, out var kind))
                        {
                            return ArgParseResult.Fail($"无法识别语言“{value}”，可用值：e/expression、s/statements、p/program、sql。");
                        }

                        language = kind;
                        break;
                    }

                case "cx" or "cxname":
                    {
                        var value = inlineValue ?? TakeValue(args, ref index, "-cx");
                        if (string.IsNullOrWhiteSpace(value))
                        {
                            return ArgParseResult.Fail("-cx 需要一个连接名称，例如 -cx=demo。");
                        }

                        connection = value.Trim();
                        break;
                    }

                case "format":
                    {
                        var value = inlineValue ?? TakeValue(args, ref index, "-format");
                        if (value is null)
                        {
                            return ArgParseResult.Fail("-format 需要一个值，例如 -format=json。");
                        }

                        if (!TryParseFormat(value, out format))
                        {
                            return ArgParseResult.Fail($"无法识别输出格式“{value}”，可用值：text、json、csv。");
                        }

                        break;
                    }

                case "warn":
                    warn = true;
                    break;
                case "compile" or "compileonly":
                    compile = true;
                    break;
                case "nunuget":
                    refreshNuGet = true;
                    break;
                case "noinfo":
                    noInfo = true;
                    break;
                case "optimize":
                    optimize = true;
                    break;
                case "recompile":
                    recompile = true;
                    break;
                default:
                    return ArgParseResult.Fail($"未知选项：{argument}。");
            }
        }

        if (script is null)
        {
            return ArgParseResult.Fail("缺少脚本文件路径。");
        }

        return new ArgParseResult(
            new CliArgs(
                script,
                language,
                connection,
                format,
                warn,
                compile,
                refreshNuGet,
                noInfo,
                optimize,
                recompile,
                scriptArgs),
            Error: null,
            ShowHelp: false);
    }

    public static bool TryParseLanguage(string value, out QueryKind kind)
    {
        switch (value.Trim().ToLowerInvariant())
        {
            case "e" or "expression" or "c# expression":
                kind = QueryKind.Expression;
                return true;
            case "s" or "statements" or "c# statements":
                kind = QueryKind.Statements;
                return true;
            case "p" or "program" or "c# program":
                kind = QueryKind.Program;
                return true;
            // SQL 是独立语言模式（不走 Roslyn）：没有 XML 头的 .sql 文本、
            // 或临时把一份 C# 脚本按 SQL 跑，都要能显式指定。
            // 「设置里的默认语言」那份映射（QueryLanguageSetting）本来就有 sql，
            // 只有这里漏了，于是两个入口对同一件事给出不同答案。
            case "sql":
                kind = QueryKind.Sql;
                return true;
            default:
                kind = QueryKind.Expression;
                return false;
        }
    }

    public static bool TryParseFormat(string value, out OutputFormat format)
    {
        switch (value.Trim().ToLowerInvariant())
        {
            case "text":
                format = OutputFormat.Text;
                return true;
            case "json":
                format = OutputFormat.Json;
                return true;
            case "csv" or "csvi":
                format = OutputFormat.Csv;
                return true;
            default:
                format = OutputFormat.Text;
                return false;
        }
    }

    private static bool IsOption(string argument)
    {
        if (argument.Length == 0 || argument[0] != '-')
        {
            return false;
        }

        return argument.Length > 1;
    }

    private static (string Name, string? Value) Split(string argument)
    {
        var body = argument[1..];
        if (body.StartsWith('-'))
        {
            body = body[1..];
        }

        var separator = body.IndexOfAny(['=', ':']);
        return separator < 0
            ? (body, null)
            : (body[..separator], body[(separator + 1)..]);
    }

    private static string? TakeValue(string[] args, ref int index, string option)
    {
        if (index + 1 >= args.Length)
        {
            return null;
        }

        var value = args[index + 1];
        if (IsOption(value))
        {
            return null;
        }

        index++;
        return value;
    }
}
