using System.Collections.ObjectModel;
using System.Xml.Linq;

namespace LinqCode.Core.Queries;

/// <summary>
/// .linq 头部。只读写 v1 已知元素；未知元素原样保留，避免旧版本破坏新文件（ADR-0006）。
/// </summary>
public sealed partial class QueryHeader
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
}
