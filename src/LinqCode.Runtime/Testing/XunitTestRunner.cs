using System.Diagnostics;
using System.Reflection;

namespace LinqCode.Runtime.Testing;

/// <summary>一次测试运行的统计。</summary>
public readonly record struct TestRunSummary(int Passed, int Failed, int Skipped)
{
    public int Total => Passed + Failed + Skipped;
}

/// <summary>
/// 反射式 xUnit 运行器：发现 <c>[Fact]</c>/<c>[Theory]</c> 并逐条调用。
/// </summary>
/// <remarks>
/// 不引 runner 库、不生成测试项目：查询程序集就在当前进程（宿主）里，
/// 直接反射即可。天花板是不支持 fixture / IAsyncLifetime / MemberData / Skip 表达式，
/// 只覆盖「属性 + InlineData + Task 返回」这类常见写法。
/// ponytail: 属性按类型名匹配（FactAttribute 等），不绑死 xunit 版本；
/// 升级路径是换成 xunit.runner.utility 的官方发现器。
/// </remarks>
public static class XunitTestRunner
{
    public static TestRunSummary Run(Assembly assembly, Action<string>? write = null)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        return Run(OrderedTypes(assembly), write);
    }

    /// <summary>只跑给定类型集合；单独抽出来是为了让单元测试注入假测试类，避免把测试程序集整个跑一遍。</summary>
    internal static TestRunSummary Run(IEnumerable<Type> types, Action<string>? write = null)
    {
        var emit = write ?? Console.WriteLine;
        var passed = 0;
        var failed = 0;
        var skipped = 0;

        foreach (var type in types.Where(type => type is { IsClass: true, IsAbstract: false })
                                  .OrderBy(type => type.FullName, StringComparer.Ordinal))
        {
            object? instance = null;
            var instanceError = false;
            foreach (var method in OrderedMethods(type))
            {
                var fact = FindAttribute(method, "FactAttribute");
                var theory = FindAttribute(method, "TheoryAttribute");
                if (fact is null && theory is null)
                {
                    continue;
                }

                if (SkipReason(fact ?? theory!) is { } reason)
                {
                    skipped++;
                    emit($"⊘ {type.Name}.{method.Name}（跳过：{reason}）");
                    continue;
                }

                var arguments = theory is null
                    ? new List<object?[]> { Array.Empty<object?>() }
                    : InlineData(method);
                if (arguments.Count == 0)
                {
                    skipped++;
                    emit($"⊘ {type.Name}.{method.Name}（没有 InlineData）");
                    continue;
                }

                foreach (var row in arguments)
                {
                    var label = arguments.Count > 1 || theory is not null
                        ? $"{type.Name}.{method.Name}({string.Join(", ", row.Select(Format))})"
                        : $"{type.Name}.{method.Name}";

                    // 每个测试一条实例：xunit 也按测试方法新建，避免状态串场。
                    if (!method.IsStatic && instance is null && !instanceError)
                    {
                        try
                        {
                            instance = Activator.CreateInstance(type);
                        }
                        catch (Exception ex)
                        {
                            instanceError = true;
                            failed++;
                            emit($"✗ {label}（无法创建测试类：{Describe(ex)}）");
                            continue;
                        }
                    }

                    var stopwatch = Stopwatch.StartNew();
                    try
                    {
                        var value = method.Invoke(method.IsStatic ? null : instance, row);
                        AwaitIfNeeded(value);
                        stopwatch.Stop();
                        passed++;
                        emit($"✓ {label}（{stopwatch.Elapsed.TotalMilliseconds:F0} ms）");
                    }
                    catch (Exception ex)
                    {
                        stopwatch.Stop();
                        failed++;
                        emit($"✗ {label}（{stopwatch.Elapsed.TotalMilliseconds:F0} ms）{Describe(ex)}");
                    }
                }
            }
        }

        emit($"共 {passed + failed + skipped} 个测试：{passed} 通过，{failed} 失败，{skipped} 跳过");
        return new TestRunSummary(passed, failed, skipped);
    }

    private static IEnumerable<Type> OrderedTypes(Assembly assembly)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            // 部分依赖缺失时仍要跑已加载出来的类型，而不是整批失败。
            return ex.Types.Where(type => type is not null).ToArray()!;
        }
    }

    private static IEnumerable<MethodInfo> OrderedMethods(Type type) =>
        type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static)
            .Where(method => !method.IsSpecialName)
            .OrderBy(method => method.MetadataToken);

    private static CustomAttributeData? FindAttribute(MethodInfo method, string attributeName)
    {
        foreach (var attribute in method.GetCustomAttributesData())
        {
            if (string.Equals(attribute.AttributeType.Name, attributeName, StringComparison.Ordinal))
            {
                return attribute;
            }
        }

        return null;
    }

    private static string? SkipReason(CustomAttributeData attribute)
    {
        foreach (var argument in attribute.NamedArguments)
        {
            if (argument.MemberName == "Skip" && argument.TypedValue.Value is string { Length: > 0 } reason)
            {
                return reason;
            }
        }

        return null;
    }

    private static List<object?[]> InlineData(MethodInfo method)
    {
        var rows = new List<object?[]>();
        foreach (var attribute in method.GetCustomAttributesData())
        {
            if (!string.Equals(attribute.AttributeType.Name, "InlineDataAttribute", StringComparison.Ordinal))
            {
                continue;
            }

            // [InlineData(params object?[])]：Roslyn 会把实参包成单个数组参数。
            if (attribute.ConstructorArguments.Count == 1
                && attribute.ConstructorArguments[0].Value is IReadOnlyCollection<CustomAttributeTypedArgument> items)
            {
                rows.Add(items.Select(item => item.Value).ToArray());
                continue;
            }

            rows.Add(attribute.ConstructorArguments.Select(argument => argument.Value).ToArray());
        }

        return rows;
    }

    private static void AwaitIfNeeded(object? value)
    {
        if (value is Task task)
        {
            task.GetAwaiter().GetResult();
        }
    }

    private static string Describe(Exception exception)
    {
        var real = exception is TargetInvocationException { InnerException: { } inner } ? inner : exception;
        return real.Message;
    }

    private static string Format(object? value) => value switch
    {
        null => "null",
        string text => "\"" + text + "\"",
        _ => value.ToString() ?? string.Empty,
    };
}
