using System.Reflection;

namespace LinqCode.Host.Inspection;

internal static partial class NativeInspector
{
// 符号播种：反射遍历所有类型/方法/构造/接口实现映射，逐个 PrepareMethod 并登记地址。
    /// <summary>为编译产物中的方法预编译并记录地址，反汇编时用真实符号代替裸地址。</summary>
    private static SymbolMap BuildSymbols(Assembly assembly)
    {
        var map = new SymbolMap();
        foreach (var type in SafeGetTypes(assembly))
        {
            if (type.ContainsGenericParameters)
            {
                continue;
            }

            const BindingFlags declared = BindingFlags.DeclaredOnly
                | BindingFlags.Instance | BindingFlags.Static
                | BindingFlags.Public | BindingFlags.NonPublic;

            foreach (var method in type.GetMethods(declared))
            {
                map.Add(method);
            }

            foreach (var constructor in type.GetConstructors(declared))
            {
                map.Add(constructor);
            }

            if (!type.IsInterface)
            {
                foreach (var contract in type.GetInterfaces())
                {
                    InterfaceMapping mapping;
                    try
                    {
                        mapping = type.GetInterfaceMap(contract);
                    }
                    catch (Exception ex) when (ex is ArgumentException or NotSupportedException
                        or InvalidOperationException or TypeLoadException)
                    {
                        continue;
                    }

                    foreach (var target in mapping.TargetMethods)
                    {
                        map.Add(target);
                    }
                }
            }
        }

        return map;
    }

    private static IEnumerable<Type> SafeGetTypes(Assembly assembly)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            return ex.Types.Where(type => type is not null).Select(type => type!);
        }
    }
}
