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
    // 标量判定与限制换算：走不进递归的类型在这里一次判完。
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
