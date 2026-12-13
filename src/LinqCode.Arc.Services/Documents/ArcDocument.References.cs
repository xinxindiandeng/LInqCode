using System.Collections.ObjectModel;
using System.Text.Json;
using System.Threading.Channels;
using System.Windows.Input;
using LinqCode.Abstractions.Collections;
using LinqCode.Abstractions.Connections;
using LinqCode.Abstractions.Debugging;
using LinqCode.Abstractions.Execution;
using LinqCode.Abstractions.Inspection;
using LinqCode.Abstractions.NuGet;
using LinqCode.Abstractions.Results;
using LinqCode.Abstractions.Semantic;
using LinqCode.Arc.Services.Connections;
using LinqCode.Arc.Services.Debugging;
using LinqCode.Arc.Services.Mvvm;
using LinqCode.Arc.Services.Results;
using LinqCode.Core.Layout;
using LinqCode.Core.Queries;

namespace LinqCode.Arc.Services.Documents;

public partial class ArcDocument
{
    /// <summary>工具栏语言下拉的选项（供 XAML 直接绑）。</summary>
    public IReadOnlyList<string> Languages => LanguageOptions;

    /// <summary>工具栏运行时下拉的选项（本机已安装的 .NET，含 Auto）。</summary>
    public IReadOnlyList<RuntimeOption> Runtimes => RuntimeCatalog.Options;

    /// <summary>工具栏连接下拉的选项：所有连接共用同一份仓库。</summary>
    public ObservableCollection<ArcConnection> Connections => _connections?.Connections ?? NoConnections;

    /// <summary>连接管理能力；离屏构造的文档可以为空（界面据此隐藏连接控件）。</summary>
    public ArcConnectionService? ConnectionService => _connections;

    /// <summary>
    /// 当前标签使用的连接。SQL 查询必须有它；C# 查询选了它就会把连接交给会话，
    /// 供 <c>Dapper</c> / ADO.NET 等代码在运行时取用。
    /// </summary>
    public ArcConnection? Connection
    {
        get => _connection;
        set
        {
            if (!SetProperty(ref _connection, value))
            {
                return;
            }

            RaisePropertyChanged(nameof(ConnectionDisplay));
        }
    }

    public string ConnectionDisplay => Connection?.Name ?? Loc("Schema.NoConnection", "未选择连接");

    /// <summary>NuGet 还原能力；离屏构造的文档可以为空（界面据此隐藏管理器）。</summary>
    public IPackageRestorer? PackageRestorer => _restorer;

    /// <summary>语法/语义服务；界面建语义编辑器时从这里取，文档本身不调用它。</summary>
    public ISemanticService? SemanticService => _semantic;

    /// <summary>当前文件头的一份独立副本（只读用途：对话框初始化、设置页预览）。</summary>
    /// <remarks>返回副本而不是原对象：外部拿到引用后随手改一个字段而忘记落盘，是这类「改了没生效」bug 的常客。</remarks>
    public QueryHeader HeaderSnapshot => ParseForEdit().Header.Clone();

    /// <summary>
    /// 改写文件头并立刻落回编辑器文本。引用与属性对话框、命名空间导入都走这一个口。
    /// </summary>
    public void EditHeader(Action<QueryHeader> edit)
    {
        ArgumentNullException.ThrowIfNull(edit);

        var document = ParseForEdit();
        edit(document.Header);
        WriteHeader(document);
    }

    /// <summary>文件头里的 NuGet 引用；头部暂时写坏时返回空表，不让读取动作抛异常。</summary>
    public IReadOnlyList<NuGetReference> NuGetReferences => ParseForEdit().Header.NuGetReferences;

    /// <summary>实际要还原的包：文件头 + 正文内联 <c>#r "nuget:…"</c>（同一个包以头部为准）。</summary>
    public IReadOnlyList<NuGetReference> EffectiveNuGetReferences => ParseForEdit().EffectiveNuGetReferences;

    /// <summary>文件头里的程序集引用（<c>&lt;Reference&gt;</c>），供「引用与属性」对话框与冒烟核对。</summary>
    public IReadOnlyList<string> AssemblyReferences => ParseForEdit().Header.References;

    /// <summary>文件头里额外导入的命名空间。</summary>
    public IReadOnlyList<string> Namespaces => ParseForEdit().Header.Namespaces;

    /// <summary>文件头里排除的命名空间（从默认导入里挖掉的那些）。</summary>
    public IReadOnlyList<string> RemovedNamespaces => ParseForEdit().Header.RemoveNamespaces;

    /// <summary>已还原的程序集路径（语义快照与编译器共用）。</summary>
    public IReadOnlyList<string> RestoredReferences => _restoredReferences;

    /// <summary>引用还原完成。语义层据此补算诊断与补全。</summary>
    public event EventHandler? ReferencesRestored;

    /// <summary>
    /// 在文件头里登记一个 NuGet 引用（同 Id 覆盖版本）。
    /// </summary>
    /// <remarks>
    /// 首次安装会在文本顶部生成 XML 头部；File-Based App 的 <c>#:</c> 指令行留在正文里，
    /// 编译器与语义服务都会先把它们剥成等长空格，因此不会重复生效。
    /// </remarks>
    public void AddNuGetReference(string id, string? version)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        var document = ParseForEdit();
        var references = document.Header.NuGetReferences;
        var reference = new NuGetReference(id, string.IsNullOrWhiteSpace(version) ? null : version);
        var index = references.FindIndex(item => string.Equals(item.Id, id, StringComparison.OrdinalIgnoreCase));
        if (index >= 0)
        {
            references[index] = reference;
        }
        else
        {
            references.Add(reference);
        }

        WriteHeader(document);
    }

    /// <summary>从文件头移除一个 NuGet 引用（按 Id，忽略大小写）。</summary>
    public void RemoveNuGetReference(string id)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        var document = ParseForEdit();
        var removed = document.Header.NuGetReferences.RemoveAll(
            reference => string.Equals(reference.Id, id, StringComparison.OrdinalIgnoreCase));
        if (removed == 0)
        {
            return;
        }

        WriteHeader(document);
    }

    /// <summary>
    /// 还原当前头部里的 NuGet 引用，返回可交给编译器的程序集路径。
    /// </summary>
    /// <remarks>命中缓存时只读目录，不联网；引用没变时直接复用上一次的结果。</remarks>
    public async Task<IReadOnlyList<string>> RestoreNuGetAsync(CancellationToken cancellationToken = default)
    {
        var references = ParseForEdit().EffectiveNuGetReferences;
        var key = string.Join("|", references.Select(reference => reference.ToString()));
        if (TryGetRestored(key, out var restored))
        {
            return restored;
        }

        if (references.Count == 0)
        {
            ApplyRestored(key, []);
            return _restoredReferences;
        }

        if (_restorer is null)
        {
            throw new InvalidOperationException(Loc("Documents.NoNuGetRestorer", "当前组合根没有配置 NuGet 还原器。"));
        }

        var packages = references
            .Select(reference => new PackageRef(reference.Id, reference.Version ?? string.Empty))
            .ToArray();
        return ApplyRestored(
            key,
            await _restorer.RestoreAsync(packages, cancellationToken).ConfigureAwait(true));
    }

    /// <summary>
    /// 语义服务用的快照：正文取完整编辑器文本（XML 头部是合法注释，偏移与编辑器一致），
    /// 并带上当前的语言模式与已还原的程序集。
    /// </summary>
    public DocumentSnapshot CreateSnapshot()
    {
        var document = ParseForEdit();
        if (_languageOverride is { } overridden)
        {
            document.Header.SetKind(overridden);
        }

        return new DocumentSnapshot(
            document.WithCode(Code),
            new CompileOptions
            {
                QueryDirectory = _executionOptions.WorkingDirectory ?? Environment.CurrentDirectory,
                RuntimeVersion = Runtime.Version ?? document.Header.RuntimeVersion,
                // 头部声明的 <Reference>/<GACReference> 与 NuGet 还原结果一起交给编译器与语义层。
                AdditionalReferences = HeaderReferences.Compose(document.Header, _restoredReferences),
            });
    }

    /// <summary>成对读取已还原结果：避免读到「新 key + 旧 paths」的半更新状态。</summary>
    private bool TryGetRestored(string key, out IReadOnlyList<string> references)
    {
        lock (_restoreLock)
        {
            references = _restoredReferences;
            return string.Equals(key, _restoredKey, StringComparison.Ordinal);
        }
    }

    private IReadOnlyList<string> ApplyRestored(string key, IReadOnlyList<string> paths)
    {
        IReadOnlyList<string> applied;
        lock (_restoreLock)
        {
            // key 与 paths 必须成对更新：并发还原交错写会留下「keyB + pathsA」的错误组合。
            _restoredKey = key;
            _restoredReferences = paths;
            applied = _restoredReferences;
        }

        ReferencesRestored?.Invoke(this, EventArgs.Empty);
        return applied;
    }

    /// <summary>解析当前文本。编辑器正文不带头部（头部存在 _fileHeader 里），所以这里把文件头拼回去；
    /// 用户后来自己往正文里写了头部或指令注释时，以编辑器文本为准。</summary>
    private QueryDocument ParseForEdit()
    {
        try
        {
            var parsed = QueryDocument.Parse(Code);
            return parsed.HadHeader || parsed.IsFileBasedApp || _fileHeader is null
                ? parsed
                : new QueryDocument(_fileHeader, Code, hadHeader: false);
        }
        catch (QueryParseException)
        {
            return new QueryDocument(_fileHeader ?? new QueryHeader(), Code, hadHeader: false);
        }
    }

    /// <summary>落盘用的完整文档：编辑器正文 + 文件头（若正文没有自带头部）。</summary>
    public QueryDocument ParseForSave() => ParseForEdit();

    /// <summary>把修改后的头部写回编辑器文本（代码正文原样保留）。</summary>
    private void WriteHeader(QueryDocument document)
    {
        Code = document.WithHeader(document.Header).ToFileText();
        RaisePropertyChanged(nameof(NuGetReferences));
        RaisePropertyChanged(nameof(AssemblyReferences));
        RaisePropertyChanged(nameof(Namespaces));
        RaisePropertyChanged(nameof(RemovedNamespaces));
    }

}
