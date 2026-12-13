using LinqCode.Core.Queries;

namespace LinqCode.UI.Shell;

// 语言/框架下拉与文件头：.linq 头部的引用、命名空间、连接都在这里改写。
// 改头部的收尾统一是「通知 Document + 置脏」，头部只在保存时落盘。
public sealed partial class QueryTabViewModel
{
    public string Language
    {
        get => _language;
        set
        {
            if (!SetProperty(ref _language, value))
            {
                return;
            }

            var previous = _document.Header.Kind;
            var kind = KindFor(value);
            _document.Header.SetKind(kind);
            _syntaxCode = null;
            if (kind == QueryKind.Program && previous != QueryKind.Program)
            {
                Code = EnsureProgramEntry(Code);
            }

            // 语言切换只触发后台解析，不阻塞属性 setter（UI 线程）。
            _ = EnsureSyntaxAsync();
            OnPropertyChanged(nameof(Document));
            OnPropertyChanged(nameof(SemanticOptions));
            OnPropertyChanged(nameof(SqlText));
            OnPropertyChanged(nameof(IsFrameworkSelectorVisible));
            if (!_suppressDirty)
            {
                IsDirty = true;
            }
        }
    }

    public RuntimeOption Runtime
    {
        get => _runtime;
        set
        {
            value ??= RuntimeOptions[0];
            if (!SetProperty(ref _runtime, value))
            {
                return;
            }

            _document.Header.RuntimeVersion = value.Version;
            OnPropertyChanged(nameof(Document));
            // 语义分析要跟着选中的运行时走，否则编辑器按宿主版本误报。
            OnPropertyChanged(nameof(SemanticOptions));
            if (!_suppressDirty)
            {
                IsDirty = true;
            }
        }
    }

    /// <summary>
    /// 工具栏的“.NET”版本选择是否可见：SQL 查询由数据库驱动执行，不经过 Roslyn 编译。
    /// </summary>
    /// <remarks>
    /// 参考实现（LINQPad）在 .sql 查询里同样隐藏语言/框架下拉：留着它等于给用户一个
    /// "选了也没用"的开关，而这比直接不显示更容易让人误以为编译参数没生效。
    /// </remarks>
    public bool IsFrameworkSelectorVisible => _document.Header.Kind != QueryKind.Sql;

    /// <summary>
    /// 本脚本是否启用「我的扩展库」（头部 <c>DisableMyExtensions</c> 的取反）。
    /// 与其它头部字段一样先改文档、保存时才写进 .linq，所以这里只置脏不重编译。
    /// </summary>
    public bool MyExtensionsEnabled
    {
        get => !_document.Header.DisableMyExtensions;
        set
        {
            if (value == MyExtensionsEnabled)
            {
                return;
            }

            EditHeader(header => header.DisableMyExtensions = !value);
            OnPropertyChanged();
        }
    }

    /// <summary>安装 NuGet 引用；同名旧版本会先被替换。</summary>
    public void AddNuGetReference(string id, string? version)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        var normalized = string.IsNullOrWhiteSpace(version) ? null : version.Trim();
        var existing = _document.Header.NuGetReferences
            .FirstOrDefault(reference => string.Equals(reference.Id, id, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
        {
            if (string.Equals(existing.Version, normalized, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            _document.Header.NuGetReferences.Remove(existing);
        }

        _document.Header.NuGetReferences.Add(new NuGetReference(id, normalized));
        OnPropertyChanged(nameof(Document));
        OnPropertyChanged(nameof(SemanticOptions));
        IsDirty = true;
    }

    /// <summary>移除指定的 NuGet 引用，返回是否确实移除了。</summary>
    public bool RemoveNuGetReference(string id)
    {
        var removed = _document.Header.NuGetReferences
            .RemoveAll(reference => string.Equals(reference.Id, id, StringComparison.OrdinalIgnoreCase));
        if (removed == 0)
        {
            return false;
        }

        OnPropertyChanged(nameof(Document));
        OnPropertyChanged(nameof(SemanticOptions));
        IsDirty = true;
        return true;
    }

    /// <summary>文件头里的程序集引用（对话框与「引用」入口共用）。</summary>
    public IReadOnlyList<string> AssemblyReferences => _document.Header.References;

    /// <summary>文件头里额外导入的命名空间。</summary>
    public IReadOnlyList<string> Namespaces => _document.Header.Namespaces;

    /// <summary>文件头里排除的命名空间。</summary>
    public IReadOnlyList<string> RemovedNamespaces => _document.Header.RemoveNamespaces;

    /// <summary>
    /// 改写文件头（引用与属性对话框的落盘口）。
    /// </summary>
    /// <remarks>
    /// 与 <see cref="AddNuGetReference"/> 同一套收尾：改变的是「文档」，不是编辑器里的文本，
    /// 所以要显式通知 <see cref="Document"/> 并置脏 —— 头部在实际保存时才写进 .linq。
    /// </remarks>
    public void EditHeader(Action<QueryHeader> edit)
    {
        ArgumentNullException.ThrowIfNull(edit);

        edit(_document.Header);
        OnPropertyChanged(nameof(Document));
        OnPropertyChanged(nameof(SemanticOptions));
        OnPropertyChanged(nameof(AssemblyReferences));
        OnPropertyChanged(nameof(Namespaces));
        OnPropertyChanged(nameof(RemovedNamespaces));
        IsDirty = true;
    }

    /// <summary>把工具栏连接选择写回头部；null 表示当前查询不使用连接。</summary>
    public void SetHeaderConnection(string? id, string? displayName)
    {
        var existing = _document.Header.Connection;
        if (id is null && displayName is null)
        {
            if (existing is null)
            {
                return;
            }

            _document.Header.Connection = null;
        }
        else if (existing is not null
                 && string.Equals(existing.Id, id, StringComparison.OrdinalIgnoreCase)
                 && string.Equals(existing.DisplayName, displayName, StringComparison.Ordinal))
        {
            return;
        }
        else if (existing is not null && string.Equals(existing.Id, id, StringComparison.OrdinalIgnoreCase))
        {
            existing.DisplayName = displayName;
        }
        else
        {
            _document.Header.Connection = new ConnectionHeader
            {
                Id = id,
                DisplayName = displayName,
            };
        }

        OnPropertyChanged(nameof(Document));
        if (!_suppressDirty)
        {
            IsDirty = true;
        }
    }
}
