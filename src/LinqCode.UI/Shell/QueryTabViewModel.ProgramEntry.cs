using LinqCode.Core.Queries;
using LinqCode.Core.Text;

namespace LinqCode.UI.Shell;

// 切到 Program 模式时补 Main 骨架的纯函数：无状态、不碰字段，可单独测。
// 指令(using/#:/shebang)必须留在 Main 外面，方法体内不允许 using 指令。
public sealed partial class QueryTabViewModel
{
    /// <summary>切到 Program 模式时，给还没有入口的文档补一份可编辑的 <c>Main</c> 骨架。</summary>
    /// <remarks>
    /// 【为什么放在 ViewModel】语言下拉是编辑态操作：切到 Program 后用户第一件事就是往里写代码，
    /// 编辑器里没有 <c>Main</c> 只会得到"编译成功却找不到入口"的报错。参考实现（LINQPad）切换语言时
    /// 同样会插入入口；demo 里的模板带英文注释，这里只插入代码骨架。
    /// 【边界】已有 Main 不重复插；纯表达式原样保留（Program 模式下 WrapperGenerator 仍按表达式求值）；
    /// 语句包进 Main；看起来是成员/类型声明的代码把骨架放在前面，避免把类型塞进方法体这种必失败改法。
    /// </remarks>
    private static string EnsureProgramEntry(string code)
    {
        if (QueryKindDetector.HasMainMethod(code))
        {
            return code;
        }

        // 含 await 的代码必须包进 async 方法，否则切到 Program 模式后包出来的
        // 普通 void Main 会触发 CS4033（示例三就是这种写法）。
        var signature = CodeText.ContainsAwait(code) ? "async Task Main()" : "void Main()";
        var skeleton = signature + Environment.NewLine
            + "{" + Environment.NewLine
            + EditorIndent + Environment.NewLine
            + "}" + Environment.NewLine;

        if (string.IsNullOrWhiteSpace(code))
        {
            return skeleton;
        }

        // 没有分号也没有花括号的代码按表达式对待：Program 模式本身就能直接求值，不需要入口。
        if (!code.Contains(';') && !code.Contains('{'))
        {
            return code;
        }

        var (directives, body) = SplitDirectives(code);
        if (LooksLikeMember(body))
        {
            return directives + skeleton + Environment.NewLine + body.TrimStart();
        }

        var indented = string.Join(
            Environment.NewLine,
            body.TrimEnd().Replace("\r\n", "\n", StringComparison.Ordinal)
                .Split('\n')
                .Select(line => line.Length == 0 ? line : EditorIndent + line));

        return directives
            + signature + Environment.NewLine
            + "{" + Environment.NewLine
            + indented + Environment.NewLine
            + "}" + Environment.NewLine;
    }

    /// <summary>文件头的 using 指令必须留在 Main 外面，方法体内不允许 using 指令。</summary>
    private static (string Directives, string Body) SplitDirectives(string code)
    {
        var lines = code.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var index = 0;
        for (; index < lines.Length; index++)
        {
            var trimmed = lines[index].Trim();
            if (trimmed.Length == 0 || IsUsingDirective(trimmed) || IsFileDirective(trimmed))
            {
                continue;
            }

            break;
        }

        if (index == 0)
        {
            return (string.Empty, code);
        }

        var directives = string.Join(Environment.NewLine, lines[..index]).TrimEnd();
        var body = string.Join(Environment.NewLine, lines[index..]);
        return (directives + Environment.NewLine + Environment.NewLine, body);
    }

    /// <summary>shebang / #: 文件头指令不属于语句，必须留在 Main 外面。</summary>
    private static bool IsFileDirective(string line) =>
        line.StartsWith("#!", StringComparison.Ordinal) || line.StartsWith("#:", StringComparison.Ordinal);

    private static bool IsUsingDirective(string line)
    {
        if (!line.StartsWith("using ", StringComparison.Ordinal))
        {
            return false;
        }

        var rest = line["using ".Length..].TrimStart();
        // using var x = ...; 与 using (...) 是语句，不是 using 指令。
        return !rest.StartsWith("var ", StringComparison.Ordinal) && !rest.StartsWith('(');
    }

    private static bool LooksLikeMember(string body) => CodeText.ContainsMemberDeclaration(body);
}
