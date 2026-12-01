using System.Dynamic;
using System.Reflection;

namespace LINQPad;

public static partial class Util
{
    // 对象 → ExpandoObject：把「属性/字段」摊平成字典，好交给需要字典的 API（DataTable、
    // 动态绑定、第三方模板引擎），也方便脚本里按名字取值。
    /// <summary>把一个对象摊平成 <see cref="ExpandoObject"/>。</summary>
    /// <param name="value">要摊平的对象；字典与 <see cref="ExpandoObject"/> 原样复制。</param>
    /// <param name="include">要包含的成员模式，逗号或空格分隔，支持 <c>*</c> 与 <c>?</c>；默认 <c>"*"</c>。</param>
    /// <param name="exclude">要排除的成员模式；排除优先于包含。</param>
    /// <param name="nameOrder">按成员名排序（便于两次导出做 diff）；默认保持声明顺序。</param>
    public static ExpandoObject ToExpando(
        object? value,
        string include = "*",
        string exclude = "",
        bool nameOrder = false) =>
        ToExpando(value, include, exclude, nameOrder, includePrivate: false);

    /// <summary>把一个对象摊平成 <see cref="ExpandoObject"/>（可带上非公开成员）。</summary>
    /// <param name="includePrivate">
    /// 是否包含非公开属性/字段。参考实践里这条用于诊断：把内部状态一起导出来看。
    /// </param>
    public static ExpandoObject ToExpando(
        object? value,
        string include,
        string exclude,
        bool nameOrder,
        bool includePrivate)
    {
        if (value is null)
        {
            return new ExpandoObject();
        }

        // 字典走「键即列名」，不再反射：否则 ExpandoObject 会被摊成
        // Count / Keys / Values 这些成员，用户想要的数据一个都不在里面。
        if (value is System.Collections.IDictionary || value is System.Collections.Generic.IDictionary<string, object>)
        {
            return FromEntries(
                ScriptMembers.Entries(value),
                ScriptMembers.ParsePatterns(include),
                ScriptMembers.ParsePatterns(exclude),
                nameOrder);
        }

        var names = ScriptMembers.Filter(
            ScriptMembers.Names(value.GetType(), includePrivate),
            ScriptMembers.ParsePatterns(include),
            ScriptMembers.ParsePatterns(exclude));

        IEnumerable<string> ordered = nameOrder ? names.OrderBy(name => name, StringComparer.Ordinal) : names;
        return FromEntries(
            ordered.Select(name => new KeyValuePair<string, object?>(name, ScriptMembers.ValueOf(value, name))),
            [],
            [],
            nameOrder: false);
    }

    /// <summary>按给定的成员清单摊平（参考实现的 <c>ToExpando(value, IEnumerable&lt;MemberInfo&gt;)</c>）。</summary>
    /// <remarks>
    /// 这个重载给「已经自己挑好成员」的调用方用：比如先 <c>typeof(T).GetProperties()</c>
    /// 过滤一道，再交给这里取值，避免再用名字匹配一遍。
    /// </remarks>
    public static ExpandoObject ToExpando(object? value, IEnumerable<MemberInfo> include)
    {
        ArgumentNullException.ThrowIfNull(include);
        if (value is null)
        {
            return new ExpandoObject();
        }

        return FromEntries(
            include.Select(member => new KeyValuePair<string, object?>(member.Name, ValueOfMember(value, member))),
            [],
            [],
            nameOrder: false);
    }

    /// <summary>取一个 <see cref="MemberInfo"/> 的值；不认识的成员类型返回 <see langword="null"/>。</summary>
    private static object? ValueOfMember(object instance, MemberInfo member) => member switch
    {
        PropertyInfo { CanRead: true } property when property.GetIndexParameters().Length == 0 =>
            property.GetValue(instance),
        FieldInfo field => field.GetValue(instance),
        _ => null,
    };

    /// <summary>把键值对装进 <see cref="ExpandoObject"/>，并套一层模式过滤。</summary>
    private static ExpandoObject FromEntries(
        IEnumerable<KeyValuePair<string, object?>> entries,
        IReadOnlyList<string> include,
        IReadOnlyList<string> exclude,
        bool nameOrder)
    {
        // 只保留「键」这一层过滤：值不再展开，摊平只做一层 —— 递归摊平会让
        // A.B.C 这类深层结构变成一个巨大的平表，列名还会重名。
        var filtered = entries.Where(pair =>
            (include.Count == 0 || include.Any(pattern => ScriptMembers.Matches(pattern, pair.Key)))
            && !exclude.Any(pattern => ScriptMembers.Matches(pattern, pair.Key)));

        if (nameOrder)
        {
            filtered = filtered.OrderBy(pair => pair.Key, StringComparer.Ordinal);
        }

        IDictionary<string, object?> result = new ExpandoObject();
        foreach (var pair in filtered)
        {
            result[pair.Key] = pair.Value;
        }

        return (ExpandoObject)result;
    }
}
