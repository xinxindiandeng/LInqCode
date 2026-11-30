using System.Reflection;
using System.Runtime.CompilerServices;

namespace LinqCode.Host.Inspection;

internal static partial class NativeInspector
{
// 地址→符号容器：双向登记（跳板地址与真实地址都记）、方法起始判定、按相邻起点估算代码长度。
    private sealed class SymbolMap
    {
        private readonly SortedDictionary<ulong, string> _nameByAddress = [];
        private readonly HashSet<ulong> _codeStarts = [];
        private ulong[] _addresses = [];

        public void Add(MethodBase method)
        {
            if (method.ContainsGenericParameters || method.DeclaringType?.ContainsGenericParameters == true)
            {
                return;
            }

            try
            {
                if (method.GetMethodBody() is null)
                {
                    return;
                }

                RuntimeHelpers.PrepareMethod(method.MethodHandle);
                var pointer = method.MethodHandle.GetFunctionPointer();
                var address = ResolveEntry(pointer);
                var symbol = MethodSymbol(method);
                _nameByAddress.TryAdd((ulong)pointer, symbol);
                _nameByAddress.TryAdd(address, symbol);
                _codeStarts.Add(address);
            }
            catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException
                or ArgumentException or TypeLoadException or BadImageFormatException
                or System.Security.SecurityException)
            {
                // 无法 JIT 的方法不参与符号解析。
            }
        }

        public bool TryGetName(ulong address, out string name)
        {
            if (_nameByAddress.TryGetValue(address, out var found))
            {
                name = found;
                return true;
            }

            var resolved = ResolveEntry(unchecked((nint)address));
            return _nameByAddress.TryGetValue(resolved, out name!);
        }

        public bool IsMethodStart(ulong address) => _nameByAddress.ContainsKey(address);

        /// <summary>按已知方法起始地址估算当前方法代码上界，避免把相邻方法一起反汇编。</summary>
        public int LengthOf(ulong address)
        {
            if (_addresses.Length == 0)
            {
                _addresses = _codeStarts.Order().ToArray();
            }

            foreach (var candidate in _addresses)
            {
                if (candidate <= address)
                {
                    continue;
                }

                var length = (long)(candidate - address);
                return length is > 0 and <= MaxCodeBytes ? (int)length : MaxCodeBytes;
            }

            return MaxCodeBytes;
        }

        private static string MethodSymbol(MethodBase method)
        {
            var type = method.DeclaringType is null ? string.Empty : method.DeclaringType.FullName + ".";
            var parameters = string.Join(", ", method.GetParameters().Select(parameter => ParameterName(parameter.ParameterType)));
            return $"{type}{method.Name}({parameters})";
        }

        private static string ParameterName(Type type)
        {
            if (type.IsByRef)
            {
                return ParameterName(type.GetElementType()!) + " ByRef";
            }

            if (type.IsArray)
            {
                return ParameterName(type.GetElementType()!) + "[]";
            }

            if (type.IsGenericParameter)
            {
                return type.Name;
            }

            if (type.IsGenericType && !type.IsGenericTypeDefinition)
            {
                var definition = type.GetGenericTypeDefinition();
                var arguments = string.Join(", ", type.GetGenericArguments().Select(ParameterName));
                return definition.Name + "<" + arguments + ">";
            }

            return type.FullName ?? type.Name;
        }
    }
}
