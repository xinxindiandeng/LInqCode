using System.Collections;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using LinqCode.Core.Limits;

namespace LinqCode.Core.Results;

/// <summary>把任意 .NET 对象转换为中立对象图；处理循环引用、深度与元素上限。</summary>
public sealed class ObjectNodeBuilder
{
    // 键弱引用：查询程序集里的类型随 ALC 卸载后，成员元数据不会把类型钉在宿主里。
    private static readonly ConditionalWeakTable<Type, TypeMembers> MemberCache = new();

    private sealed record TypeMembers(PropertyInfo[] Properties, FieldInfo[] Fields);

    public ObjectNode Build(object? value, BuildOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var path = options.DetectCycles ? new HashSet<object>(ReferenceEqualityComparer.Instance) : null;
        var budget = options.MaxNodes;
        var limits = ToLimits(options);
        return BuildCore(value, options, limits, path, depth: 0, ref budget);
    }

    private static ObjectNode BuildCore(
        object? value,
        BuildOptions options,
        ResultLimits limits,
        HashSet<object>? path,
        int depth,
        ref int budget)
    {
        if (budget <= 0)
        {
            var exhausted = ScalarNode.From(value, limits);
            exhausted.IsTruncated = true;
            exhausted.TruncationNote = $"[结果过大，已截断：节点上限 {options.MaxNodes}]";
            return exhausted;
        }

        budget--;

        if (value is null)
        {
            return ScalarNode.From(null, limits);
        }

        var type = value.GetType();
        if (value is System.Linq.Expressions.Expression expression)
        {
            return ScalarNode.From(expression.ToString(), limits);
        }

        if (depth == 0 && value is XName or XNamespace)
        {
            return ScalarNode.From(value, limits);
        }

        if (IsScalar(type))
        {
            return ScalarNode.From(value, limits);
        }

        if (depth >= options.MaxDepth)
        {
            var truncated = ScalarNode.From(value, limits);
            truncated.IsTruncated = true;
            truncated.TruncationNote = $"[已达到最大深度 {options.MaxDepth}]";
            return truncated;
        }

        var isReference = !type.IsValueType;
        if (isReference && path is not null && !path.Add(value))
        {
            var circular = new ScalarNode(value, "[循环引用]", type.Name, isNull: false);
            circular.IsCircular = true;
            return circular;
        }

        try
        {
            return BuildComposite(value, type, options, limits, path, depth, ref budget);
        }
        finally
        {
            if (isReference && path is not null)
            {
                path.Remove(value);
            }
        }
    }

    private static ObjectNode BuildComposite(
        object value,
        Type type,
        BuildOptions options,
        ResultLimits limits,
        HashSet<object>? path,
        int depth,
        ref int budget)
    {
        if (value is System.Dynamic.ExpandoObject expando)
        {
            return BuildExpando(expando, type, options, limits, path, depth, ref budget);
        }

        if (value is IDictionary dictionary)
        {
            return BuildDictionary(dictionary, type, options, limits, path, depth, ref budget);
        }

        if (value is IEnumerable enumerable)
        {
            return BuildList(enumerable, type, options, limits, path, depth, ref budget);
        }

        if (value is Exception exception)
        {
            var node = new ObjectNode(ObjectNodeKind.Exception, type.FullName ?? type.Name);
            node.AddMember("Message", ScalarNode.From(exception.Message, limits));
            node.AddMember("Type", ScalarNode.From(type.FullName ?? type.Name, limits));
            if (exception.StackTrace is { } stackTrace)
            {
                node.AddMember("StackTrace", ScalarNode.From(stackTrace, limits));
            }

            if (exception.InnerException is { } inner)
            {
                node.AddMember("InnerException", BuildCore(inner, options, limits, path, depth + 1, ref budget));
            }

            return node;
        }

        var result = new ObjectNode(ObjectNodeKind.Object, type.Name);
        var members = GetMembers(type);

        var added = 0;
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var property in members.Properties)
        {
            if (added >= options.MaxElements)
            {
                result.IsTruncated = true;
                result.TruncationNote = $"[仅显示前 {options.MaxElements} 个成员]";
                break;
            }

            try
            {
                var propertyValue = property.GetValue(value);
                result.AddMember(property.Name, BuildCore(propertyValue, options, limits, path, depth + 1, ref budget));
            }
            catch (TargetInvocationException ex) when (ex.InnerException is NotSupportedException)
            {
                names.Add(property.Name);
                continue;
            }
            catch (TargetInvocationException ex)
            {
                result.AddMember(property.Name, BuildCore(ex.InnerException ?? ex, options, limits, path, depth + 1, ref budget));
            }
            catch (NotSupportedException)
            {
                names.Add(property.Name);
                continue;
            }
            catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
            {
                result.AddMember(property.Name, ScalarNode.From($"<读取失败: {ex.GetType().Name}>", limits));
            }

            names.Add(property.Name);
            added++;
        }

        // ValueTuple 等类型的值放在公共字段而非属性中；LINQPad 会展示这些字段。
        foreach (var field in members.Fields)
        {
            if (names.Contains(field.Name))
            {
                continue;
            }

            if (added >= options.MaxElements)
            {
                result.IsTruncated = true;
                result.TruncationNote = $"[仅显示前 {options.MaxElements} 个成员]";
                break;
            }

            try
            {
                result.AddMember(field.Name, BuildCore(field.GetValue(value), options, limits, path, depth + 1, ref budget));
            }
            catch (NotSupportedException)
            {
                continue;
            }
            catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
            {
                result.AddMember(field.Name, ScalarNode.From($"<读取失败: {ex.GetType().Name}>", limits));
            }

            added++;
        }

        return result;
    }

    private static ObjectNode BuildExpando(
        System.Dynamic.ExpandoObject expando,
        Type type,
        BuildOptions options,
        ResultLimits limits,
        HashSet<object>? path,
        int depth,
        ref int budget)
    {
        var result = new ObjectNode(ObjectNodeKind.Object, type.Name);
        var added = 0;
        foreach (var entry in (IDictionary<string, object?>)expando)
        {
            if (added >= options.MaxElements)
            {
                result.IsTruncated = true;
                result.TruncationNote = $"[仅显示前 {options.MaxElements} 个成员]";
                break;
            }

            result.AddMember(entry.Key, BuildCore(entry.Value, options, limits, path, depth + 1, ref budget));
            added++;
        }

        return result;
    }

    private static ListNode BuildDictionary(
        IDictionary dictionary,
        Type type,
        BuildOptions options,
        ResultLimits limits,
        HashSet<object>? path,
        int depth,
        ref int budget)
    {
        var list = new ListNode(type.Name, dictionary.Count);
        var added = 0;
        foreach (DictionaryEntry entry in dictionary)
        {
            if (added >= options.MaxElements || budget <= 0)
            {
                list.IsTruncated = true;
                list.TruncationNote = $"[仅显示前 {options.MaxElements} 项，共 {dictionary.Count} 项]";
                break;
            }

            budget--;
            var pair = new ObjectNode(ObjectNodeKind.Object);
            pair.AddMember("Key", BuildCore(entry.Key, options, limits, path, depth + 1, ref budget));
            pair.AddMember("Value", BuildCore(entry.Value, options, limits, path, depth + 1, ref budget));
            list.Add(pair);
            added++;
        }

        return list;
    }

    private static ListNode BuildList(
        IEnumerable enumerable,
        Type type,
        BuildOptions options,
        ResultLimits limits,
        HashSet<object>? path,
        int depth,
        ref int budget)
    {
        int? totalCount = enumerable is ICollection collection ? collection.Count : null;
        var list = new ListNode(type.Name, totalCount);
        var added = 0;
        foreach (var item in enumerable)
        {
            if (added >= options.MaxElements)
            {
                list.IsTruncated = true;
                list.TruncationNote = totalCount is { } count
                    ? $"[仅显示前 {options.MaxElements} 项，共 {count} 项]"
                    : $"[仅显示前 {options.MaxElements} 项]";
                break;
            }

            list.Add(BuildCore(item, options, limits, path, depth + 1, ref budget));
            added++;
        }

        return list;
    }

    private static TypeMembers GetMembers(Type type) =>
        MemberCache.GetValue(type, static target => new TypeMembers(
            CollectOrderedProperties(target),
            CollectOrderedFields(target)));

    /// <summary>按“基类优先”的顺序枚举属性：LINQPad 先展示基类成员，再展示派生成员。</summary>
    private static PropertyInfo[] CollectOrderedProperties(Type type)
    {
        var ordered = new List<PropertyInfo>();
        var positions = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var level in GetHierarchy(type))
        {
            foreach (var property in level.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            {
                if (!property.CanRead || property.GetIndexParameters().Length != 0)
                {
                    continue;
                }

                if (positions.TryGetValue(property.Name, out var index))
                {
                    ordered[index] = property;
                }
                else
                {
                    positions[property.Name] = ordered.Count;
                    ordered.Add(property);
                }
            }
        }

        return ordered.ToArray();
    }

    private static FieldInfo[] CollectOrderedFields(Type type)
    {
        var ordered = new List<FieldInfo>();
        var positions = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var level in GetHierarchy(type))
        {
            foreach (var field in level.GetFields(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            {
                if (positions.TryGetValue(field.Name, out var index))
                {
                    ordered[index] = field;
                }
                else
                {
                    positions[field.Name] = ordered.Count;
                    ordered.Add(field);
                }
            }
        }

        return ordered.ToArray();
    }

    private static IEnumerable<Type> GetHierarchy(Type type)
    {
        var hierarchy = new Stack<Type>();
        for (var current = type; current is not null && current != typeof(object); current = current.BaseType)
        {
            hierarchy.Push(current);
        }

        return hierarchy;
    }

    private static bool IsScalar(Type type) =>
        type.IsPrimitive
        || type.IsEnum
        || type == typeof(string)
        || type == typeof(decimal)
        || type == typeof(DateTime)
        || type == typeof(DateTimeOffset)
        || type == typeof(DateOnly)
        || type == typeof(TimeOnly)
        || type == typeof(System.Numerics.BigInteger)
        || type == typeof(Complex)
        || type == typeof(JsonDocument)
        || typeof(JsonNode).IsAssignableFrom(type)
        || typeof(XNode).IsAssignableFrom(type)
        || type == typeof(TimeSpan)
        || type == typeof(Guid)
        || type == typeof(Uri)
        || type == typeof(byte[])
        || typeof(Delegate).IsAssignableFrom(type);

    private static Limits.ResultLimits ToLimits(BuildOptions options) => new()
    {
        MaxStringLength = options.MaxStringLength,
        MaxDepth = options.MaxDepth,
        MaxElements = options.MaxElements,
    };
}
