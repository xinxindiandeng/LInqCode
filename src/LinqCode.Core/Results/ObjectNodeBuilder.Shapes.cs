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
    // 非 POCO 容器：Expando、字典、列表。三者都把「键」当名字、把「值」再交给 BuildCore。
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
                result.TruncationNote = string.Create(
                    CultureInfo.InvariantCulture,
                    $"[仅显示前 {options.MaxElements} 个成员]");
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
                list.TruncationNote = string.Create(
                    CultureInfo.InvariantCulture,
                    $"[仅显示前 {options.MaxElements} 项，共 {dictionary.Count} 项]");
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
                    ? string.Create(
                        CultureInfo.InvariantCulture,
                        $"[仅显示前 {options.MaxElements} 项，共 {count} 项]")
                    : string.Create(
                        CultureInfo.InvariantCulture,
                        $"[仅显示前 {options.MaxElements} 项]");
                break;
            }

            list.Add(BuildCore(item, options, limits, path, depth + 1, ref budget));
            added++;
        }

        return list;
    }
}
