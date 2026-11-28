using System.Collections.ObjectModel;
using System.Xml.Linq;

namespace LinqCode.Core.Queries;

/// <summary>
/// .linq 头部。只读写 v1 已知元素；未知元素原样保留，避免旧版本破坏新文件（ADR-0006）。
/// </summary>
public sealed class QueryHeader
{
    private static readonly HashSet<string> KnownElements =
    [
        "Name",
        "Connection",
        "Reference",
        "GACReference",
        "NuGetReference",
        "Namespace",
        "RemoveNamespace",
        "IncludePredicateBuilder",
        "IncludeUncapsulator",
        "UseNoncollectibleLoadContext",
        "IncludeLinqToSql",
        "IncludeAspNet",
        "IncludeWinSDK",
        "DisableMyExtensions",
        "CopyLocal",
        "AutoDumpHeading",
        "CreateRuntimesFolder",
        "RuntimeVersion",
        "TransactionIsolationLevel",
        "CommandLineArgs",
        "Output",
    ];

    public QueryKind Kind { get; set; } = QueryKind.Expression;

    public bool KindWasSpecified { get; internal set; }

    /// <summary>用户显式选择查询种类；写回文件后不再由代码形态推断。</summary>
    public void SetKind(QueryKind kind)
    {
        Kind = kind;
        KindWasSpecified = true;
    }

    /// <summary>
    /// 复制一份独立的头部。执行选中要"临时把 Program 降级成语句块"，直接改原头部会把
    /// 用户脚本的语言（甚至已保存的 <c>#kind</c>）一起改掉——所以派生文档必须持有自己的副本。
    /// </summary>
    /// <remarks><see cref="Connection"/> 按引用共享：它只读，复制反而会让"改连接"在两个副本间失联。</remarks>
    public QueryHeader Clone()
    {
        var clone = new QueryHeader
        {
            Kind = Kind,
            KindWasSpecified = KindWasSpecified,
            Name = Name,
            Connection = Connection,
            IncludePredicateBuilder = IncludePredicateBuilder,
            IncludeUncapsulator = IncludeUncapsulator,
            UseNoncollectibleLoadContext = UseNoncollectibleLoadContext,
            IncludeLinqToSql = IncludeLinqToSql,
            IncludeAspNet = IncludeAspNet,
            IncludeWinSdk = IncludeWinSdk,
            DisableMyExtensions = DisableMyExtensions,
            CopyLocal = CopyLocal,
            AutoDumpHeading = AutoDumpHeading,
            CreateRuntimesFolder = CreateRuntimesFolder,
            RuntimeVersion = RuntimeVersion,
            TransactionIsolationLevel = TransactionIsolationLevel,
            CommandLineArgs = CommandLineArgs,
            Output = Output,
        };

        clone.References.AddRange(References);
        clone.GacReferences.AddRange(GacReferences);
        clone.NuGetReferences.AddRange(NuGetReferences);
        clone.Namespaces.AddRange(Namespaces);
        clone.RemoveNamespaces.AddRange(RemoveNamespaces);
        clone.UnknownElements.AddRange(UnknownElements);
        clone._warnings.AddRange(_warnings);
        return clone;
    }

    public string? Name { get; set; }

    public ConnectionHeader? Connection { get; set; }

    public List<string> References { get; } = new();

    public List<string> GacReferences { get; } = new();

    public List<NuGetReference> NuGetReferences { get; } = new();

    public List<string> Namespaces { get; } = new();

    public List<string> RemoveNamespaces { get; } = new();

    public bool IncludePredicateBuilder { get; set; }

    public bool IncludeUncapsulator { get; set; } = true;

    public bool UseNoncollectibleLoadContext { get; set; }

    public bool IncludeLinqToSql { get; set; }

    public bool IncludeAspNet { get; set; }

    public bool IncludeWinSdk { get; set; }

    public bool DisableMyExtensions { get; set; }

    public bool CopyLocal { get; set; }

    public bool AutoDumpHeading { get; set; }

    public bool CreateRuntimesFolder { get; set; }

    public string? RuntimeVersion { get; set; }

    public string? TransactionIsolationLevel { get; set; }

    public string? CommandLineArgs { get; set; }

    public string? Output { get; set; }

    public List<XElement> UnknownElements { get; } = new();

    public IReadOnlyList<string> Warnings => _warnings.AsReadOnly();

    private readonly List<string> _warnings = new();

    /// <summary>追加一条非致命警告；按文本去重，重复解析同一文件不会刷屏。</summary>
    internal void AddWarning(string warning)
    {
        if (!_warnings.Contains(warning))
        {
            _warnings.Add(warning);
        }
    }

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
