using System.Buffers;
using System.Globalization;
using System.Text;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace LinqCode.Runtime.Inspection;

/// <summary>按 demo 的 IL 视图格式输出偏移、操作数与成员名。</summary>
internal static class IlFormatter
{
    private static readonly SearchValues<char> QuotedEscapes = SearchValues.Create("\\\"\r\n\t");

    public static string TypeName(TypeReference type) => type switch
    {
        ByReferenceType byRef => TypeName(byRef.ElementType) + "&",
        PointerType pointer => TypeName(pointer.ElementType) + "*",
        ArrayType array when array.Rank > 1 => TypeName(array.ElementType) + "[" + new string(',', array.Rank - 1) + "]",
        ArrayType array => TypeName(array.ElementType) + "[]",
        GenericInstanceType generic =>
            StripArity(generic.ElementType.Name) + " <" + string.Join(", ", generic.GenericArguments.Select(TypeName)) + ">",
        GenericParameter parameter => parameter.Name,
        OptionalModifierType modifier => TypeName(modifier.ElementType),
        RequiredModifierType modifier => TypeName(modifier.ElementType),
        PinnedType pinned => TypeName(pinned.ElementType),
        SentinelType sentinel => TypeName(sentinel.ElementType),
        _ => StripArity(type.Name),
    };

    public static string MethodName(MethodReference method)
    {
        var name = method.Name;
        Func<TypeReference, string> format = TypeName;
        if (method is GenericInstanceMethod generic && generic.GenericArguments.Count > 0)
        {
            name += "<" + string.Join(",", generic.GenericArguments.Select(TypeName)) + ">";
            format = type => Substitute(type, generic);
        }

        var prefix = TypeName(method.DeclaringType) + ".";
        if (name is ".ctor" or ".cctor")
        {
            return prefix + name;
        }

        var parameters = string.Join(", ", method.Parameters.Select(parameter => format(parameter.ParameterType)));
        return $"{prefix}{name} ({parameters})";
    }

    /// <summary>把方法签名里的 !!N 泛型参数替换为调用处实参，输出 demo 中的 <c>Start&lt;&lt;Main&gt;d__9&gt; (&lt;Main&gt;d__9&amp;)</c> 形式。</summary>
    private static string Substitute(TypeReference type, GenericInstanceMethod generic) => type switch
    {
        ByReferenceType byRef => Substitute(byRef.ElementType, generic) + "&",
        GenericParameter parameter when parameter.Type == GenericParameterType.Method
            && parameter.Position < generic.GenericArguments.Count =>
            TypeName(generic.GenericArguments[parameter.Position]),
        _ => TypeName(type),
    };

    public static string FieldName(FieldReference field) => TypeName(field.DeclaringType) + "." + field.Name;

    public static string MemberName(MemberReference member) => member switch
    {
        MethodReference method => MethodName(method),
        FieldReference field => FieldName(field),
        PropertyReference property => TypeName(property.DeclaringType) + "." + property.Name,
        EventReference @event => TypeName(@event.DeclaringType) + "." + @event.Name,
        TypeReference type => TypeName(type),
        _ => member.Name,
    };

    public static string Operand(Instruction instruction)
    {
        var operand = instruction.Operand;
        return operand switch
        {
            null => string.Empty,
            string text => Quote(text),
            Instruction target => Target(target),
            Instruction[] targets => string.Join(", ", targets.Select(Target)),
            MethodReference method => MethodName(method),
            FieldReference field => FieldName(field),
            TypeReference type => TypeName(type),
            ParameterDefinition parameter => Index(parameter.Index),
            VariableDefinition variable => Index(variable.Index),
            CallSite callSite => callSite.FullName,
            int value when instruction.OpCode.Code == Code.Ldc_I4 => Constant(BitConverter.GetBytes(value), value),
            sbyte value => Constant([(byte)value], (byte)value),
            byte value => Constant([value], value),
            short value => Constant(BitConverter.GetBytes(value), value),
            ushort value => Constant(BitConverter.GetBytes(value), value),
            uint value => Constant(BitConverter.GetBytes(value), value),
            long value => Constant(BitConverter.GetBytes(value), value),
            ulong value => Constant(BitConverter.GetBytes(value), value),
            float single => Constant(BitConverter.GetBytes(single), single),
            double number => Constant(BitConverter.GetBytes(number), number),
            _ => operand.ToString() ?? string.Empty,
        };
    }

    public static string FormatLine(Instruction instruction)
    {
        var operand = Operand(instruction);
        return string.Create(
            CultureInfo.InvariantCulture,
            $"IL_{instruction.Offset:X4}\t{instruction.OpCode.Name}\t{operand}");
    }

    public static string Quote(string text)
    {
        if (text.AsSpan().IndexOfAny(QuotedEscapes) < 0)
        {
            return string.Concat("\"", text, "\"");
        }

        var builder = new StringBuilder(text.Length + 8);
        builder.Append('"');
        foreach (var ch in text)
        {
            switch (ch)
            {
                case '\\': builder.Append("\\\\"); break;
                case '"': builder.Append("\\\""); break;
                case '\r': builder.Append("\\r"); break;
                case '\n': builder.Append("\\n"); break;
                case '\t': builder.Append("\\t"); break;
                default: builder.Append(ch); break;
            }
        }

        builder.Append('"');
        return builder.ToString();
    }

    public static string StripArity(string name)
    {
        var index = name.IndexOf('`', StringComparison.Ordinal);
        return index < 0 ? name : name[..index];
    }

    private static string Target(Instruction instruction) =>
        "IL_" + instruction.Offset.ToString("X4", CultureInfo.InvariantCulture);

    private static string Index(int index) => index.ToString("x2", CultureInfo.InvariantCulture);

    private static string Constant(byte[] bytes, IFormattable value)
    {
        var hex = string.Join(" ", bytes.Select(item => item.ToString("X2", CultureInfo.InvariantCulture)));
        return string.Create(
            CultureInfo.InvariantCulture,
            $"{hex}  // {value.ToString(null, CultureInfo.InvariantCulture)}");
    }
}
