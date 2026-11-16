using Lp.Core.Queries;

namespace Lp.Cli.ArgParsing;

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
    public const string UsageText =
        """
        Usage: lprun [<options>] <scriptfile> [<script-args>]

        options: (all case-insensitive)
         -format={text|json|csv}    Output format (default: text).
         -lang=<language>           Overrides the script language (e/s/p or expression/statements/program).
         -cx=<connection-name>      Sets/overrides the script's connection.
         -warn                      Writes compiler warnings to stderr.
         -compile                   Only compiles the script and emits query.dll.
         -optimize                  Enables compiler optimizations.
         -recompile                 Ignores the compile cache.
         -nunuget                   Freshens NuGet references to the latest version.
         -noinfo                    Suppresses informational messages on stderr.

        scriptfile: Path to a .linq (or plain source) file.
        script-args: Arguments following the script path are passed to the script.
        """;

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
                            return ArgParseResult.Fail($"无法识别语言“{value}”，可用值：e/expression、s/statements、p/program。");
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
