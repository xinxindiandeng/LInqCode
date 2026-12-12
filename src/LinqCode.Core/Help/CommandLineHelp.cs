namespace LinqCode.Core.Help;

/// <summary>
/// 命令行用法文本的唯一来源：CLI 的 <c>--help</c> 与两端「帮助 → 命令行帮助」共用同一份。
/// </summary>
/// <remarks>
/// 之所以放在内核而不是 <c>LinqCode.Cli</c>：界面需要展示它，而 WPF 工程不引用 CLI。
/// 文本随代码一起发布，避免出现「界面上的帮助与真实参数对不上」。
/// </remarks>
public static class CommandLineHelp
{
    public const string UsageText =
        """
        Usage: lprun [<options>] <scriptfile> [<script-args>]

        options: (all case-insensitive)
         -format={text|json|csv}    Output format (default: text).
         -lang=<language>           Overrides the script language (e/s/p/sql or expression/statements/program/sql).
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
}
