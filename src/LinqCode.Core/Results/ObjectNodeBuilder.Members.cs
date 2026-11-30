using System.Collections;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using LinqCode.Core.Limits;

namespace LinqCode.Core.Results;

public sealed partial class ObjectNodeBuilder
{
    // 成员发现：按类型缓存反射结果、按继承链自下而上排序、字段与属性分开收集。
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
}
