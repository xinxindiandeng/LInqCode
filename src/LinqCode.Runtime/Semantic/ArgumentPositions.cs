using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace LinqCode.Runtime.Semantic;

/// <summary>实参列表里的位置计算：补全的"期望类型"与参数提示共用，避免两处各数一遍逗号。</summary>
internal static class ArgumentPositions
{
    /// <summary>光标落在第几个实参上：数它前面有几个逗号。</summary>
    /// <remarks>
    /// 用逗号数而不是"光标所在 Argument 的索引"：补全/提示触发时最后一个实参可能还没写完
    /// （<c>Foo(a, |</c> 里根本没有第二个 Argument 节点），数逗号对残缺源码天然免疫。
    /// </remarks>
    public static int IndexAt(BaseArgumentListSyntax list, int position)
    {
        var index = 0;
        foreach (var separator in list.Arguments.GetSeparators())
        {
            if (separator.SpanStart < position)
            {
                index++;
            }
        }

        return index;
    }

    /// <summary>光标处的具名实参名（<c>Foo(name: |</c>）；不是具名实参时返回 null。</summary>
    /// <remarks>
    /// 取"光标之前最近的那个实参"的具名标记，而不是"光标是否落在 NameColon 内"：
    /// 用户敲到 <c>name: </c> 时插入符已经在冒号之后、值的位置上，若按 NameColon 区间判断必然漏判。
    /// </remarks>
    public static string? NameAt(BaseArgumentListSyntax list, int position)
    {
        ArgumentSyntax? current = null;
        foreach (var argument in list.Arguments)
        {
            if (argument.SpanStart > position)
            {
                break;
            }

            current = argument;
        }

        return current?.NameColon?.Name.Identifier.ValueText;
    }

    /// <summary>
    /// 光标所在实参的源码区间（生成代码坐标）；光标停在逗号之后、还没写实参时返回空区间。
    /// </summary>
    /// <remarks>
    /// 判据用 <c>Start &lt;= position &lt;= End</c>（含两端）：用户敲完 <c>"a"</c> 就把插入符停在
    /// <c>Span.End</c> 上，若用半开区间，最常见的"刚填完这个参数"反而圈不出来。
    /// <para>
    /// 必须按**节点区间**匹配，不能按 <see cref="IndexAt"/> 的下标去取 <c>Arguments[index]</c>：
    /// 具名实参可以乱序（<c>Foo(b: 1, a: |</c>），下标与实参节点不是一一对应。
    /// </para>
    /// </remarks>
    public static TextSpan SpanAt(BaseArgumentListSyntax list, int position)
    {
        foreach (var argument in list.Arguments)
        {
            if (argument.Span.Start <= position && position <= argument.Span.End)
            {
                return argument.Span;
            }
        }

        return default;
    }
}
