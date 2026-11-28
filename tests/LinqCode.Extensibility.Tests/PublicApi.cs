using System.Globalization;
using System.Reflection;
using System.Text;

namespace LinqCode.Extensibility.Tests;

/// <summary>AC-EXT-02/03：生成稳定的公开 API 文本并与基线比较，同时检测框架类型泄漏。</summary>
internal static class PublicApi
{
    private static readonly string[] FrameworkAssemblies =
    [
        "PresentationFramework",
        "PresentationCore",
        "WindowsBase",
        "System.Windows.Forms",
        "System.Windows.Extensions",
        "System.Drawing",
        "System.Drawing.Common",
    ];

    public static string Describe(Assembly assembly)
    {
        var sb = new StringBuilder();
        foreach (var type in assembly.GetExportedTypes().OrderBy(t => t.FullName, StringComparer.Ordinal))
        {
            sb.Append(TypeHeader(type)).Append('\n');
            foreach (var member in (type.IsEnum ? EnumMembers(type) : Members(type)).OrderBy(m => m, StringComparer.Ordinal))
            {
                sb.Append("  ").Append(member).Append('\n');
            }
        }

        return sb.ToString();
    }

    public static IReadOnlyList<string> FindFrameworkTypes(Assembly assembly)
    {
        var found = new SortedSet<string>(StringComparer.Ordinal);
        Collect(assembly, found);
        foreach (var type in assembly.GetExportedTypes())
        {
            CollectType(type, found);
            if (type.BaseType is { } baseType)
            {
                CollectType(baseType, found);
            }

            foreach (var implemented in type.GetInterfaces())
            {
                CollectType(implemented, found);
            }

            const BindingFlags flags = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
            foreach (var ctor in type.GetConstructors(flags))
            {
                CollectParameters(ctor.GetParameters(), found);
            }

            foreach (var method in type.GetMethods(flags))
            {
                CollectType(method.ReturnType, found);
                CollectParameters(method.GetParameters(), found);
            }

            foreach (var property in type.GetProperties(flags))
            {
                CollectType(property.PropertyType, found);
            }

            foreach (var field in type.GetFields(flags))
            {
                CollectType(field.FieldType, found);
            }

            foreach (var evt in type.GetEvents(flags))
            {
                if (evt.EventHandlerType is { } handler)
                {
                    CollectType(handler, found);
                }
            }
        }

        return found.ToArray();
    }

    public static bool ReferencesFramework(Assembly assembly) =>
        assembly.GetReferencedAssemblies().Any(r => FrameworkAssemblies.Contains(r.Name, StringComparer.OrdinalIgnoreCase));

    private static void Collect(Assembly assembly, ISet<string> found)
    {
        foreach (var reference in assembly.GetReferencedAssemblies())
        {
            if (FrameworkAssemblies.Contains(reference.Name, StringComparer.OrdinalIgnoreCase))
            {
                found.Add("assembly reference: " + reference.Name);
            }
        }
    }

    private static void CollectType(Type type, ISet<string> found)
    {
        if (type.IsByRef || type.IsArray || type.IsPointer)
        {
            if (type.GetElementType() is { } element)
            {
                CollectType(element, found);
            }

            return;
        }

        if (type.IsGenericParameter)
        {
            return;
        }

        if (type.IsGenericType)
        {
            foreach (var argument in type.GetGenericArguments())
            {
                CollectType(argument, found);
            }

            type = type.GetGenericTypeDefinition();
        }

        var assemblyName = type.Assembly.GetName().Name;
        if (assemblyName is not null && FrameworkAssemblies.Contains(assemblyName, StringComparer.OrdinalIgnoreCase))
        {
            found.Add(type.FullName ?? type.Name);
        }
    }

    private static void CollectParameters(IEnumerable<ParameterInfo> parameters, ISet<string> found)
    {
        foreach (var parameter in parameters)
        {
            CollectType(parameter.ParameterType, found);
        }
    }

    private static string TypeHeader(Type type)
    {
        var kind = type.IsEnum ? "enum"
            : type.IsInterface ? "interface"
            : type.IsValueType ? "struct"
            : type.IsAbstract && type.IsSealed ? "static class"
            : type.IsAbstract ? "abstract class"
            : type.IsSealed ? "sealed class"
            : "class";

        var parts = new List<string>();
        if (!type.IsInterface && type.BaseType is { } baseType
            && baseType != typeof(object) && baseType != typeof(ValueType) && baseType != typeof(Enum))
        {
            parts.Add(FormatType(baseType));
        }

        parts.AddRange(type.GetInterfaces().Select(FormatType).OrderBy(x => x, StringComparer.Ordinal));
        var header = $"{kind} {type.FullName!.Replace('+', '.')}";
        return parts.Count == 0 ? header : header + " : " + string.Join(", ", parts);
    }

    private static IEnumerable<string> EnumMembers(Type type)
    {
        foreach (var name in Enum.GetNames(type).OrderBy(x => x, StringComparer.Ordinal))
        {
            var value = Convert.ToInt64(Enum.Parse(type, name), CultureInfo.InvariantCulture);
            yield return $"{name} = {value}";
        }
    }

    private static IEnumerable<string> Members(Type type)
    {
        const BindingFlags flags = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

        foreach (var ctor in type.GetConstructors(flags))
        {
            yield return $"public .ctor({Parameters(ctor.GetParameters())})";
        }

        foreach (var method in type.GetMethods(flags).Where(m =>
                     (!m.IsSpecialName || m.Name.StartsWith("op_", StringComparison.Ordinal))
                     && !m.Name.StartsWith('<') && !m.Name.Contains('>')))
        {
            var generic = method.IsGenericMethodDefinition
                ? "<" + string.Join(", ", method.GetGenericArguments().Select(static a => a.Name)) + ">"
                : string.Empty;
            yield return $"public {WithSpace(MethodModifiers(method))}{FormatType(method.ReturnType)} {method.Name}{generic}({Parameters(method.GetParameters())})";
        }

        foreach (var property in type.GetProperties(flags))
        {
            var getter = property.GetMethod?.IsPublic == true ? property.GetMethod : null;
            var setter = property.SetMethod?.IsPublic == true ? property.SetMethod : null;
            if (getter is null && setter is null)
            {
                continue;
            }

            var accessors = new List<string>();
            if (getter is not null)
            {
                accessors.Add("get;");
            }

            if (setter is not null)
            {
                accessors.Add(IsInitOnly(setter) ? "init;" : "set;");
            }

            var accessor = getter ?? setter!;
            yield return $"public {WithSpace(MemberModifiers(accessor))}{FormatType(property.PropertyType)} {property.Name} {{ {string.Join(" ", accessors)} }}";
        }

        foreach (var field in type.GetFields(flags))
        {
            if (!field.IsSpecialName)
            {
                yield return $"public {(field.IsStatic ? "static " : string.Empty)}{(field.IsInitOnly ? "readonly " : string.Empty)}{FormatType(field.FieldType)} {field.Name}";
            }
        }

        foreach (var evt in type.GetEvents(flags))
        {
            yield return $"public event {FormatType(evt.EventHandlerType!)} {evt.Name}";
        }
    }

    private static bool IsInitOnly(MethodInfo setter) =>
        setter.ReturnParameter.GetRequiredCustomModifiers()
            .Contains(typeof(System.Runtime.CompilerServices.IsExternalInit));

    private static string MethodModifiers(MethodInfo method) => MemberModifiers(method);

    private static string WithSpace(string modifier) => modifier.Length == 0 ? string.Empty : modifier + " ";

    private static string MemberModifiers(MethodInfo method)
    {
        if (method.IsStatic)
        {
            return "static";
        }

        if (method.IsAbstract)
        {
            return "abstract";
        }

        if (method.IsVirtual && method.GetBaseDefinition() != method)
        {
            return "override";
        }

        return method.IsVirtual ? "virtual" : string.Empty;
    }

    private static string Parameters(IReadOnlyList<ParameterInfo> parameters) =>
        string.Join(", ", parameters.Select(p => FormatType(p.ParameterType) + " " + p.Name));

    private static string FormatType(Type type)
    {
        if (type.IsByRef)
        {
            return FormatType(type.GetElementType()!) + "&";
        }

        if (type.IsArray)
        {
            return FormatType(type.GetElementType()!) + (type.GetArrayRank() == 1 ? "[]" : "[" + new string(',', type.GetArrayRank() - 1) + "]");
        }

        if (type.IsGenericParameter)
        {
            return type.Name;
        }

        if (type.IsGenericType)
        {
            var definition = type.GetGenericTypeDefinition();
            var name = definition.FullName ?? definition.Name;
            name = name.Replace('+', '.');
            var tick = name.IndexOf('`', StringComparison.Ordinal);
            if (tick >= 0)
            {
                name = name[..tick];
            }

            return name + "<" + string.Join(", ", type.GetGenericArguments().Select(FormatType)) + ">";
        }

        var full = type.FullName ?? type.Name;
        full = full.Replace('+', '.');
        var index = full.IndexOf('`', StringComparison.Ordinal);
        return index >= 0 ? full[..index] : full;
    }
}
