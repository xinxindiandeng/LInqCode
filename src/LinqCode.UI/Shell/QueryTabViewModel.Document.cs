using System.IO;
using LinqCode.Core.Queries;

namespace LinqCode.UI.Shell;

// 文档身份与脏标记：FilePath / Title / IsDirty 是「这个页签代表什么」的三件套，
// 改标题逻辑必看 IsDirty 的通知链；ReplaceDocument 是整份换文档的唯一入口。
public sealed partial class QueryTabViewModel
{
    public string? FilePath
    {
        get => _filePath;
        private set
        {
            if (SetProperty(ref _filePath, value))
            {
                OnPropertyChanged(nameof(Title));
            }
        }
    }

    public string Title
    {
        get
        {
            if (string.IsNullOrEmpty(FilePath))
            {
                return (_untitledName ?? _localizer["App.Untitled"]) + (IsDirty ? " *" : string.Empty);
            }

            return Path.GetFileName(FilePath) + (IsDirty ? " *" : string.Empty);
        }
    }

    public bool IsDirty
    {
        get => _isDirty;
        private set
        {
            if (SetProperty(ref _isDirty, value))
            {
                OnPropertyChanged(nameof(Title));
            }
        }
    }

    /// <summary>热重载：只对已经运行过的查询自动重跑。</summary>
    public bool HasRun { get; set; }

    /// <summary>编辑器内容发生变化；用于热重载自动重跑。</summary>
    public event EventHandler? CodeEdited;

    /// <summary>当前代码 + 头部组成的文档快照；按代码版本缓存，避免每次读取都分配。</summary>
    public QueryDocument Document => _documentView ??= _document.WithCode(Code);

    public void ReplaceDocument(QueryDocument document, string? filePath)
    {
        _document = document;
        _documentView = null;
        _language = LabelFor(document.Header.Kind);
        _runtime = RuntimeLabelFor(document.Header.RuntimeVersion);
        OnPropertyChanged(nameof(Language));
        OnPropertyChanged(nameof(Runtime));
        OnPropertyChanged(nameof(SqlText));
        OnPropertyChanged(nameof(IsFrameworkSelectorVisible));
        _suppressDirty = true;
        Code = document.Code;
        _suppressDirty = false;
        // 整份换文档时语义上下文也变了（头部引用 / 运行时），编辑器要重新算诊断。
        OnPropertyChanged(nameof(SemanticOptions));
        FilePath = filePath;
        IsDirty = false;
        ClearResults();
        HideResults();
    }

    public void MarkSaved()
    {
        IsDirty = false;
    }

    public void MarkDirty()
    {
        IsDirty = true;
    }
}
