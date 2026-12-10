using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.Loader;
using LinqCode.Abstractions.Execution;
using LinqCode.Abstractions.Results;
using LinqCode.Diagnostics.Redaction;
using LinqCode.Runtime.Results;

namespace LinqCode.Runtime.Execution;

public static partial class QueryExecutor
{
    // 调用与取值：反射调入口、必要时 await 返回值、把 TargetInvocationException 剥成内层异常。
    private static object? Invoke(Assembly assembly, CompiledQuery query, IReadOnlyList<string>? arguments)
    {
        if (query.IsProgram || query.EntryTypeName is null)
        {
            var entryPoint = assembly.EntryPoint
                ?? throw new InvalidOperationException("程序集没有入口点。");
            var parameters = entryPoint.GetParameters();
            var args = parameters.Length == 0
                ? null
                : new object?[] { arguments is null ? Array.Empty<string>() : arguments.ToArray() };
            return entryPoint.Invoke(null, args);
        }

        var typeName = query.EntryTypeName ?? throw new InvalidOperationException("编译产物缺少入口类型。");
        var methodName = query.EntryMethodName ?? "Run";
        var type = assembly.GetType(typeName, throwOnError: true)!;
        var method = type.GetMethod(methodName, BindingFlags.Public | BindingFlags.Static)
            ?? throw new MissingMethodException(typeName, methodName);
        return method.Invoke(null, null);
    }

    private static async Task<object?> AwaitIfNeededAsync(object? value)
    {
        if (value is Task task)
        {
            await task.ConfigureAwait(false);
            return task.GetType().GetProperty("Result")?.GetValue(task);
        }

        // ValueTask<T> 是结构体，装箱后不是 Task；只能按泛型定义识别，AsTask 后才能取到结果。
        if (value is not null && value.GetType().IsGenericType
            && value.GetType().GetGenericTypeDefinition() == typeof(ValueTask<>))
        {
            var boxedTask = (Task)value.GetType().GetMethod(nameof(ValueTask<int>.AsTask))!.Invoke(value, null)!;
            await boxedTask.ConfigureAwait(false);
            return boxedTask.GetType().GetProperty("Result")?.GetValue(boxedTask);
        }

        if (value is ValueTask valueTask)
        {
            await valueTask.ConfigureAwait(false);
        }

        return value;
    }

    private static Exception Unwrap(Exception exception)
    {
        while (exception is TargetInvocationException { InnerException: { } inner })
        {
            exception = inner;
        }

        return exception;
    }
}
