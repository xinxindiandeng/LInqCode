using System.Text;
using LinqCode.Core.Queries;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace LinqCode.Runtime.Compilation;

/// <summary>
/// 用 Roslyn 脚本编译（<see cref="SourceCodeKind.Script"/>）生成 Expression/Statements 查询。
/// </summary>
/// <remarks>
/// 脚本类天然提供“顶层变量是字段、顶层方法可访问它们、入口由编译器合成”的语义，
/// 因此不再需要手工拆分成员、提升变量或合成 Run/async 入口。
/// 脚本语法不接受 namespace、扩展方法容器、file 类型和 ref struct 字段，
/// 这些形态由 <see cref="WrapperGenerator"/> 继续兜底。
/// </remarks>
internal static partial class ScriptQueryGenerator
{
    public const string ScriptClassName = "LpSubmission";

    /// <param name="forceStatement">
    /// 强制按语句形态生成（不自动输出）。给「整段是表达式、但它返回 void」的重试用：
    /// <c>Util.RawHtml(...)</c> 这类工具方法包进 <c>ScriptDump.WriteAsync</c> 会 CS1503。
    /// </param>
    public static bool TryGenerate(
        QueryDocument document,
        string sourcePath,
        out GeneratedQuery query,
        string? entryPoint = null,
        bool forceStatement = false)
    {
        ArgumentNullException.ThrowIfNull(document);
        query = null!;

        var kind = QueryKindDetector.Detect(document);
        if (kind is not (QueryKind.Expression or QueryKind.Statements))
        {
            return false;
        }

        // 内联 #r "nuget:…" 的包引用已经进头部，脚本里不能再保留指令行（脚本模式会自己去解析它）。
        var code = NuGetInlineDirectives.Strip(FileBasedAppDirectives.StripDirectives(document.Code));
        // UnwrapMain 会丢掉 Main 上的 unsafe 修饰符；脚本类本身不能声明 unsafe，交回旧包装器。
        if (HasUnsafeMain(code))
        {
            return false;
        }

        code = WrapperGenerator.UnwrapMain(code);

        var root = ParseScript(code);
        if (root.ContainsDiagnostics || !CanUseScript(root, code))
        {
            return false;
        }

        var usings = WrapperGenerator.BuildUsings(document.Header);
        if (WrapperGenerator.TryExtractExpression(code, out var expression))
        {
            // 表达式自己已经 Dump 过（如 x.Dump()）：再包一层 ScriptDump 会把同一份内容输出两次。
            // forceStatement 是编译失败后的重试：整段表达式返回 void，只能按语句跑。
            var asStatement = forceStatement || WrapperGenerator.DumpsItself(expression);
            query = new GeneratedQuery(
                asStatement
                    ? BuildExpressionStatementSource(usings, expression, sourcePath)
                    : BuildExpressionSource(usings, expression, sourcePath),
                EntryTypeName: null,
                EntryMethodName: null,
                IsProgram: false,
                AutoDumpResult: !asStatement,
                IsScript: true);
            return true;
        }

        if (forceStatement)
        {
            // 不是单个表达式，语句形态与上一次编译完全一样，重试没有意义。
            return false;
        }

        code = WrapperGenerator.AutoDumpBareExpressions(code);
        var source = BuildStatementsSource(usings, code, sourcePath, root, entryPoint);
        query = new GeneratedQuery(
            source,
            EntryTypeName: null,
            EntryMethodName: null,
            IsProgram: false,
            AutoDumpResult: false,
            IsScript: true);
        return true;
    }
}
