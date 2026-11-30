using System.Text;
using LinqCode.Core.Queries;

namespace LinqCode.Runtime.Compilation;

// 头指令（QueryHeader）到 using 列表的翻译，含默认清单、排除清单与去重。
public static partial class WrapperGenerator
{
    internal static string BuildUsings(QueryHeader header)
    {
        var builder = new StringBuilder();
        // 排除清单先建好：用户写 <RemoveNamespace>System.Xml</RemoveNamespace> 的意思是
        // 「别默认给我引这个」，默认清单与显式清单都要过一遍，否则删不掉还多一条重复 using。
        var removed = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in header.RemoveNamespaces)
        {
            var trimmed = item.Trim();
            if (trimmed.Length > 0)
            {
                removed.Add(trimmed);
            }
        }

        var emitted = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in DefaultUsings)
        {
            if (removed.Contains(item) || !emitted.Add(item))
            {
                continue;
            }

            builder.Append("using ").Append(item).AppendLine(";");
        }

        if (header.IncludeUncapsulator)
        {
            builder.AppendLine("using static LinqCode.Runtime.Results.DumpExtensions;");
        }

        foreach (var item in header.Namespaces)
        {
            var trimmed = item.Trim();
            // 重复的 using 会触发 CS0105；默认清单里已有的同理只保留一条。
            if (trimmed.Length == 0 || removed.Contains(trimmed) || !emitted.Add(trimmed))
            {
                continue;
            }

            builder.Append("using ").Append(trimmed).AppendLine(";");
        }

        return builder.ToString();
    }
}
