using System.Reflection;
using System.Runtime.CompilerServices;
using LinqCode.Abstractions.Inspection;

namespace LinqCode.Host.Inspection;

internal static partial class NativeInspector
{
// 单 token 全流程：解析元数据 → 判开放泛型 → PrepareMethod → 定址/读数/定长 → 反汇编；以及给结果行用的可读方法名。
    private static NativeMethodDisassembly Disassemble(Module module, int token, SymbolMap symbols)
    {
        MethodBase? method;
        try
        {
            method = module.ResolveMethod(token);
        }
        catch (Exception ex) when (ex is ArgumentException or BadImageFormatException or TypeLoadException)
        {
            return new NativeMethodDisassembly(token, $"token 0x{token:X8}", [], ex.Message);
        }

        var name = DisplayName(method);
        if (method is null)
        {
            return new NativeMethodDisassembly(token, name, [], "无法解析方法元数据。");
        }

        if (method.ContainsGenericParameters)
        {
            return new NativeMethodDisassembly(token, name, [], "开放泛型方法无法预编译。");
        }

        try
        {
            var handle = method.MethodHandle;
            RuntimeHelpers.PrepareMethod(handle);
            var address = ResolveEntry(handle.GetFunctionPointer());
            var code = ReadCode(address, CodeLength(address, symbols, out var exact));
            if (code.Length == 0)
            {
                return new NativeMethodDisassembly(token, name, [], "无法读取本机代码内存。");
            }

            return new NativeMethodDisassembly(token, name, Decode(address, code, symbols, exact));
        }
        catch (Exception ex)
        {
            return new NativeMethodDisassembly(token, name, [], $"{ex.GetType().Name}: {ex.Message}");
        }
    }

    private static string DisplayName(MethodBase? method)
    {
        if (method is null)
        {
            return "?";
        }

        var type = method.DeclaringType is null ? string.Empty : method.DeclaringType.FullName + ".";
        var parameters = string.Join(", ", method.GetParameters().Select(parameter => TypeName(parameter.ParameterType)));
        return $"{type}{method.Name} ({parameters})";
    }

    private static string TypeName(Type? type)
    {
        if (type is null)
        {
            return "?";
        }

        if (type.IsByRef)
        {
            return TypeName(type.GetElementType()) + "&";
        }

        if (type.IsPointer)
        {
            return TypeName(type.GetElementType()) + "*";
        }

        if (type.IsArray)
        {
            return TypeName(type.GetElementType()) + "[" + new string(',', type.GetArrayRank() - 1) + "]";
        }

        if (type.IsGenericType)
        {
            var definition = type.GetGenericTypeDefinition();
            return $"{StripArity(definition.Name)}<{string.Join(", ", type.GetGenericArguments().Select(TypeName))}>";
        }

        return StripArity(type.Name);
    }

    private static string StripArity(string name)
    {
        var index = name.IndexOf('`', StringComparison.Ordinal);
        return index < 0 ? name : name[..index];
    }
}
