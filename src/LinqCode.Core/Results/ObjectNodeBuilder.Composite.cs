using System.Collections;
using System.Globalization;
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
    // 复合对象的递归主体：按类型挑构造方式（标量/枚举/字典/可枚举/POCO），并执行深度、行数、字符串长度三重限制。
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
                result.TruncationNote = string.Create(
                    CultureInfo.InvariantCulture,
                    $"[仅显示前 {options.MaxElements} 个成员]");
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
                result.TruncationNote = string.Create(
                    CultureInfo.InvariantCulture,
                    $"[仅显示前 {options.MaxElements} 个成员]");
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
}
