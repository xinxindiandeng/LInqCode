using System.Collections.ObjectModel;
using System.Xml.Linq;

namespace LinqCode.Core.Queries;

public sealed partial class QueryHeader
{
    // XML 读入：逐个元素取值，未知元素保留原样以便原样写回。
    internal static QueryHeader Read(XElement root)
    {
        var header = new QueryHeader();
        var kindText = root.Attribute("Kind")?.Value;
        if (kindText is not null)
        {
            header.KindWasSpecified = true;
            if (!TryParseKind(kindText, out var kind))
            {
                header.Kind = QueryKind.Expression;
                header._warnings.Add($"未识别的查询种类“{kindText}”，已按 Expression 处理。");
            }
            else
            {
                header.Kind = kind;
            }
        }

        header.Name = ReadString(root, "Name");
        header.Connection = root.Element("Connection") is { } connection ? ConnectionHeader.Read(connection) : null;
        ReadList(root, "Reference", header.References);
        ReadList(root, "GACReference", header.GacReferences);
        foreach (var element in root.Elements("NuGetReference"))
        {
            var value = element.Value.Trim();
            if (value.Length > 0)
            {
                header.NuGetReferences.Add(NuGetReference.Parse(value));
            }
        }

        ReadList(root, "Namespace", header.Namespaces);
        ReadList(root, "RemoveNamespace", header.RemoveNamespaces);
        header.IncludePredicateBuilder = ReadBool(root, "IncludePredicateBuilder");
        header.IncludeUncapsulator = ReadBool(root, "IncludeUncapsulator", defaultValue: true);
        header.UseNoncollectibleLoadContext = ReadBool(root, "UseNoncollectibleLoadContext");
        header.IncludeLinqToSql = ReadBool(root, "IncludeLinqToSql");
        header.IncludeAspNet = ReadBool(root, "IncludeAspNet");
        header.IncludeWinSdk = ReadBool(root, "IncludeWinSDK");
        header.DisableMyExtensions = ReadBool(root, "DisableMyExtensions");
        header.CopyLocal = ReadBool(root, "CopyLocal");
        header.AutoDumpHeading = ReadBool(root, "AutoDumpHeading");
        header.CreateRuntimesFolder = ReadBool(root, "CreateRuntimesFolder");
        header.RuntimeVersion = ReadString(root, "RuntimeVersion");
        header.TransactionIsolationLevel = ReadString(root, "TransactionIsolationLevel");
        header.CommandLineArgs = ReadString(root, "CommandLineArgs");
        header.Output = ReadString(root, "Output");

        foreach (var element in root.Elements())
        {
            if (!KnownElements.Contains(element.Name.LocalName))
            {
                header.UnknownElements.Add(new XElement(element));
                header._warnings.Add($"含未识别头部元素 <{element.Name.LocalName}>，已保留。");
            }
        }

        return header;
    }

    internal static bool TryParseKind(string text, out QueryKind kind)
    {
        if (Enum.TryParse(text, ignoreCase: true, out kind))
        {
            return true;
        }

        // 兼容参考程序中的语言细分写法，例如 "C# Expression"。
        var trimmed = text.Trim();
        var space = trimmed.LastIndexOf(' ');
        if (space > 0 && Enum.TryParse(trimmed[(space + 1)..], ignoreCase: true, out kind))
        {
            return true;
        }

        // SQL 在参考程序中写作 "SQL"，Enum.Parse 对大小写不敏感已覆盖。
        kind = QueryKind.Expression;
        return false;
    }

    private static void ReadList(XElement root, string name, List<string> target)
    {
        foreach (var element in root.Elements(name))
        {
            var value = element.Value.Trim();
            if (value.Length > 0)
            {
                target.Add(value);
            }
        }
    }

    private static string? ReadString(XElement root, string name)
    {
        var value = root.Element(name)?.Value.Trim();
        return string.IsNullOrEmpty(value) ? null : value;
    }

    private static bool ReadBool(XElement root, string name, bool defaultValue = false)
    {
        var value = ReadString(root, name);
        if (value is null)
        {
            return defaultValue;
        }

        return bool.TryParse(value, out var result) ? result : defaultValue;
    }
}
