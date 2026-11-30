using System.Text;
using LinqCode.Abstractions.Semantic;
using Microsoft.CodeAnalysis;

namespace LinqCode.Runtime.Semantic.Definition;

internal static partial class MetadataDeclarationWriter
{
    // 运算符 token 与常量字面量：两处都靠 switch 覆盖 Roslyn 枚举全量，漏一个就是编译诊断。
    /// <summary>运算符的源码写法；认不出来的（<c>op_CheckedAddition</c> 之类）退回元数据名。</summary>
    private static string OperatorToken(IMethodSymbol method) => method.Name switch
    {
        "op_Addition" => "+",
        "op_Subtraction" => "-",
        "op_Multiply" => "*",
        "op_Division" => "/",
        "op_Modulus" => "%",
        "op_UnaryNegation" => "-",
        "op_UnaryPlus" => "+",
        "op_Increment" => "++",
        "op_Decrement" => "--",
        "op_Equality" => "==",
        "op_Inequality" => "!=",
        "op_GreaterThan" => ">",
        "op_LessThan" => "<",
        "op_GreaterThanOrEqual" => ">=",
        "op_LessThanOrEqual" => "<=",
        "op_LogicalNot" => "!",
        "op_BitwiseAnd" => "&",
        "op_BitwiseOr" => "|",
        "op_ExclusiveOr" => "^",
        "op_LeftShift" => "<<",
        "op_RightShift" => ">>",
        "op_True" => "true",
        "op_False" => "false",
        "op_Implicit" => "implicit",
        "op_Explicit" => "explicit",
        _ => method.Name,
    };

    /// <summary>常量的字面量写法；枚举值在元数据里只剩数字，这里保持数字（不猜成员名）。</summary>
    private static string Literal(object? value) => value switch
    {
        null => "null",
        string text => $"\"{text}\"",
        bool flag => flag ? "true" : "false",
        char character => $"'{character}'",
        double number => number.ToString("R", System.Globalization.CultureInfo.InvariantCulture),
        float number => number.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + "f",
        decimal number => number.ToString(System.Globalization.CultureInfo.InvariantCulture) + "m",
        long number => number.ToString(System.Globalization.CultureInfo.InvariantCulture) + "L",
        ulong number => number.ToString(System.Globalization.CultureInfo.InvariantCulture) + "UL",
        _ => Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) ?? "default",
    };
}
