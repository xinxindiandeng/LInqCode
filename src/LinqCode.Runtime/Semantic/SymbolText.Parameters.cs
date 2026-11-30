using System.Xml;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;

namespace LinqCode.Runtime.Semantic;

internal static partial class SymbolText
{
    // 形参标签：名字 + 修饰符 + 类型 + 默认值，默认值要按类型给出可读写法。
    /// <summary>形参的完整写法：修饰符 + 类型 + 名字 + 默认值。补全参数提示与声明骨架共用。</summary>
    public static string ParameterLabel(IParameterSymbol parameter)
    {
        var builder = new System.Text.StringBuilder();
        if (parameter.IsParams)
        {
            builder.Append("params ");
        }
        else
        {
            switch (parameter.RefKind)
            {
                case RefKind.Ref:
                    builder.Append("ref ");
                    break;
                case RefKind.Out:
                    builder.Append("out ");
                    break;
                case RefKind.In:
                    builder.Append("in ");
                    break;
                case RefKind.RefReadOnlyParameter:
                    builder.Append("ref readonly ");
                    break;
            }
        }

        builder.Append(DeclarationType(parameter.Type)).Append(' ').Append(parameter.Name);
        if (parameter.HasExplicitDefaultValue)
        {
            builder.Append(" = ").Append(DefaultValueText(parameter));
        }

        return builder.ToString();
    }

    /// <summary>默认值的字面量写法；枚举成员尽量写回名字而不是原始数字。</summary>
    private static string DefaultValueText(IParameterSymbol parameter)
    {
        var value = parameter.ExplicitDefaultValue;
        switch (value)
        {
            case null:
                return "null";
            case string text:
                return $"\"{text}\"";
            case bool flag:
                return flag ? "true" : "false";
            case char character:
                return $"'{character}'";
        }

        if (parameter.Type.TypeKind == TypeKind.Enum)
        {
            foreach (var member in parameter.Type.GetMembers().OfType<IFieldSymbol>())
            {
                if (member.HasConstantValue && Equals(member.ConstantValue, value))
                {
                    return member.Name;
                }
            }
        }

        return Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) ?? "default";
    }
}
