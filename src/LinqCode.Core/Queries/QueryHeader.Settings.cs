using System.Collections.ObjectModel;
using System.Xml.Linq;

namespace LinqCode.Core.Queries;

public sealed partial class QueryHeader
{
    // 查询头里的各项设置：连接、引用、命名空间、编译开关。新增设置要在 Read/Write 两侧同步。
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
}
