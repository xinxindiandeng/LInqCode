using System.Collections;
using System.Globalization;
using System.Reflection;

namespace LINQPad;

/// <summary>
/// 脚本侧「把一个对象摊成成员表」的最小反射层：<c>Util.ToCsvString</c> 与 <c>Util.ToExpando</c> 共用一份规则。
/// </summary>
/// <remarks>
/// 【为什么单独一层】两处都要回答同样三个问题：哪些成员算「列」、名字怎么过滤、值怎么变成文本。
/// 各写一份的后果是「同一个对象导出成 CSV 是三列、转成 Expando 是四列」，用户没法解释。
/// <para>
/// 【顺序】先属性后字段，各自按元数据声明顺序。反射<b>不保证</b>返回声明顺序（规范上无序），
/// 但 .NET 的运行时实现一直按元数据表顺序返回；这里依赖这个事实，是为了让「导出列顺序」与
/// 用户在类里写属性的顺序一致 —— 若哪天顺序变了，导出的列序会变，但数据不会错。
/// </para>
/// </remarks>
internal static class ScriptMembers
{
    private const BindingFlags Instance = BindingFlags.Public | BindingFlags.Instance;

    /// <summary>列出可读成员名（属性在前、字段在后，去重）。</summary>
    /// <param name="type">要展开的类型。</param>
    /// <param name="includePrivate">是否连非公开成员一起列；<c>ToExpando</c> 的这个开关来自参考实现。</param>
    internal static IReadOnlyList<string> Names(Type type, bool includePrivate = false)
    {
        ArgumentNullException.ThrowIfNull(type);

        var flags = includePrivate ? Instance | BindingFlags.NonPublic : Instance;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var names = new List<string>();

        foreach (var property in type.GetProperties(flags))
        {
            // 索引器不是「一列」：它需要参数才能取值，摊平后名字会重复。
            if (property.GetIndexParameters().Length > 0 || !property.CanRead)
            {
                continue;
            }

            if (!includePrivate && property.GetMethod?.IsPublic != true)
            {
                continue;
            }

            if (seen.Add(property.Name))
            {
                names.Add(property.Name);
            }
        }

        foreach (var field in type.GetFields(flags))
        {
            if (!includePrivate && !field.IsPublic)
            {
                continue;
            }

            if (seen.Add(field.Name))
            {
                names.Add(field.Name);
            }
        }

        return names;
    }

    /// <summary>按名字取一个成员的值；取不到（或取值抛异常）时返回 <see langword="null"/>。</summary>
    /// <remarks>
    /// 属性 getter 抛异常在这里被吞掉：导出 CSV 时因为某一行的某个字段抛错就整份导不出，
    /// 比「那一格是空的」更难用。参考实现同样不因单格异常中断。
    /// </remarks>
    internal static object? ValueOf(object instance, string name)
    {
        ArgumentNullException.ThrowIfNull(instance);

        try
        {
            var type = instance.GetType();
            var property = type.GetProperty(name, Instance);
            if (property is { CanRead: true } && property.GetIndexParameters().Length == 0)
            {
                return property.GetValue(instance);
            }

            return type.GetField(name, Instance)?.GetValue(instance);
        }
        catch (Exception ex) when (ex is TargetInvocationException or MemberAccessException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>把一个值变成 CSV 单元格文本；<c>null</c> 是空单元格（不是字符串 "null"）。</summary>
    internal static string ToText(object? value, IFormatProvider? provider)
    {
        return value switch
        {
            null => string.Empty,
            string text => text,
            IFormattable formattable => formattable.ToString(null, provider),
            _ => value.ToString() ?? string.Empty,
        };
    }

    /// <summary>把 <c>"a,b,*Id"</c> 这类逗号/空格分隔的模式串拆成数组；空串表示「没给」。</summary>
    internal static string[] ParsePatterns(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return [];
        }

        return text.Split([',', ';', ' ', '\t'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    /// <summary>按 include / exclude 模式过滤成员名，并保持 include 给出的顺序。</summary>
    /// <remarks>
    /// include 为空或 <c>"*"</c> 时按类型自身的顺序；否则<b>按 include 里的顺序</b>输出 ——
    /// 脚本写 <c>membersToInclude: ["Name", "Id"]</c> 期待的就是这个列序。
    /// </remarks>
    internal static IReadOnlyList<string> Filter(
        IReadOnlyList<string> names,
        IEnumerable<string>? include,
        IEnumerable<string>? exclude = null)
    {
        ArgumentNullException.ThrowIfNull(names);

        var excludes = exclude is null ? [] : exclude.ToArray();
        bool Excluded(string name) => excludes.Any(pattern => Matches(pattern, name));

        var includes = include is null ? [] : include.ToArray();
        if (includes.Length == 0 || (includes.Length == 1 && includes[0] == "*"))
        {
            return names.Where(name => !Excluded(name)).ToArray();
        }

        var result = new List<string>();
        foreach (var pattern in includes)
        {
            foreach (var name in names)
            {
                if (Matches(pattern, name) && !Excluded(name) && !result.Contains(name, StringComparer.Ordinal))
                {
                    result.Add(name);
                }
            }
        }

        return result;
    }

    /// <summary>通配符匹配：<c>*</c> 任意长度、<c>?</c> 单个字符，其余按不区分大小写比较。</summary>
    /// <remarks>
    /// 自己实现而不用 <c>Regex</c>：模式来自脚本作者，把 <c>*</c> 转正则时要处理转义，
    /// 转错就是「过滤静默不生效」；这里的递归实现只有两个分支，行为一眼能看懂。
    /// </remarks>
    internal static bool Matches(string pattern, string name)
    {
        if (pattern.Length == 0)
        {
            return name.Length == 0;
        }

        return Step(pattern, 0, name, 0);
    }

    private static bool Step(string pattern, int p, string name, int n)
    {
        while (p < pattern.Length)
        {
            switch (pattern[p])
            {
                case '*':
                    // 连续星号等价于一个：跳过其余星号，再逐个后缀尝试。
                    while (p < pattern.Length && pattern[p] == '*')
                    {
                        p++;
                    }

                    if (p == pattern.Length)
                    {
                        return true;
                    }

                    for (var index = n; index <= name.Length; index++)
                    {
                        if (Step(pattern, p, name, index))
                        {
                            return true;
                        }
                    }

                    return false;

                case '?':
                    if (n >= name.Length)
                    {
                        return false;
                    }

                    p++;
                    n++;
                    continue;

                default:
                    if (n >= name.Length
                        || char.ToUpperInvariant(pattern[p]) != char.ToUpperInvariant(name[n]))
                    {
                        return false;
                    }

                    p++;
                    n++;
                    continue;
            }
        }

        return n == name.Length;
    }

    /// <summary>把字典（含 <c>ExpandoObject</c>）的键值对按插入顺序取出。</summary>
    internal static IEnumerable<KeyValuePair<string, object?>> Entries(object value)
    {
        if (value is IDictionary<string, object?> nullable)
        {
            return nullable;
        }

        if (value is IDictionary<string, object> plain)
        {
            return plain.Select(pair => new KeyValuePair<string, object?>(pair.Key, pair.Value));
        }

        if (value is IDictionary dictionary)
        {
            return dictionary.Cast<DictionaryEntry>()
                .Select(entry => new KeyValuePair<string, object?>(
                    Convert.ToString(entry.Key, CultureInfo.InvariantCulture) ?? string.Empty,
                    entry.Value));
        }

        return [];
    }
}
