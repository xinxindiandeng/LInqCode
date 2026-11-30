using System.Collections.ObjectModel;
using System.Xml.Linq;

namespace LinqCode.Core.Queries;

public sealed partial class QueryHeader
{
    // XML 写出：只在非默认值时才落元素，保证头文本尽量短。
    /// <summary>头部 XML 文本（不含注释包裹），用于快照与诊断。</summary>
    public string ToHeaderText() => Write().ToString();

    internal XElement Write()
    {
        var root = new XElement("Query", new XAttribute("Kind", Kind.ToString()));
        AddStrings(root, "Reference", References);
        AddStrings(root, "GACReference", GacReferences);
        foreach (var reference in NuGetReferences)
        {
            root.Add(new XElement("NuGetReference", reference.ToString()));
        }

        AddStrings(root, "Namespace", Namespaces);
        AddStrings(root, "RemoveNamespace", RemoveNamespaces);
        if (Name is not null)
        {
            root.Add(new XElement("Name", Name));
        }

        if (Connection is not null && !Connection.IsEmpty)
        {
            root.Add(Connection.Write());
        }

        AddBool(root, "IncludePredicateBuilder", IncludePredicateBuilder, defaultValue: false);
        AddBool(root, "IncludeUncapsulator", IncludeUncapsulator, defaultValue: true);
        AddBool(root, "UseNoncollectibleLoadContext", UseNoncollectibleLoadContext, defaultValue: false);
        AddBool(root, "IncludeLinqToSql", IncludeLinqToSql, defaultValue: false);
        AddBool(root, "IncludeAspNet", IncludeAspNet, defaultValue: false);
        AddBool(root, "IncludeWinSDK", IncludeWinSdk, defaultValue: false);
        AddBool(root, "DisableMyExtensions", DisableMyExtensions, defaultValue: false);
        AddBool(root, "CopyLocal", CopyLocal, defaultValue: false);
        AddBool(root, "AutoDumpHeading", AutoDumpHeading, defaultValue: false);
        AddBool(root, "CreateRuntimesFolder", CreateRuntimesFolder, defaultValue: false);
        AddString(root, "RuntimeVersion", RuntimeVersion);
        AddString(root, "TransactionIsolationLevel", TransactionIsolationLevel);
        AddString(root, "CommandLineArgs", CommandLineArgs);
        AddString(root, "Output", Output);

        foreach (var unknown in UnknownElements)
        {
            root.Add(new XElement(unknown));
        }

        return root;
    }

    private static void AddStrings(XElement root, string name, IEnumerable<string> values)
    {
        foreach (var value in values)
        {
            root.Add(new XElement(name, value));
        }
    }

    private static void AddBool(XElement root, string name, bool value, bool defaultValue)
    {
        if (value != defaultValue)
        {
            root.Add(new XElement(name, value ? "true" : "false"));
        }
    }

    private static void AddString(XElement root, string name, string? value)
    {
        if (!string.IsNullOrEmpty(value))
        {
            root.Add(new XElement(name, value));
        }
    }
}
