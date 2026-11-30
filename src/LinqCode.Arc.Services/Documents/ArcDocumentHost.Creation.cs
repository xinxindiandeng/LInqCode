using System.Collections.ObjectModel;
using LinqCode.Abstractions.Ai;
using LinqCode.Abstractions.Debugging;
using LinqCode.Abstractions.Execution;
using LinqCode.Abstractions.Inspection;
using LinqCode.Abstractions.NuGet;
using LinqCode.Abstractions.Semantic;
using LinqCode.Arc.Localization;
using LinqCode.Arc.Services.Ai;
using LinqCode.Arc.Services.Connections;
using LinqCode.Arc.Services.Mvvm;
using LinqCode.Core.Queries;

namespace LinqCode.Arc.Services.Documents;

public sealed partial class ArcDocumentHost : ObservableObject
{
    // 新建：三种入口最终都落到 CreateDocument，标题去重与初始属性复制都在这里。
    /// <param name="code">初始文本；留空表示新空白标签。</param>
    /// <returns>新建的文档。</returns>
    /// <remarks>
    /// 空白标签要落到「设置里的默认语言」上：语言下拉的初值就是它，
    /// 否则用户改了默认语言、新建标签却还是 C#，会以为设置没生效。
    /// </remarks>
    public ArcDocument NewDocument(string? code = null)
    {
        var title = $"Query{++_nextIndex}.linq";
        var document = CreateDocument(title, code ?? ArcDocument.BlankCode, filePath: null);
        if (code is null)
        {
            document.Language = Settings.DefaultLanguage;
        }

        return document;
    }

    /// <summary>沿用当前标签的语言与运行时，新建一个空白脚本。</summary>
    public ArcDocument NewDocumentSameProperties()
    {
        var source = SelectedDocument;
        var document = NewDocument();
        if (source is not null)
        {
            document.Language = source.Language;
            document.Runtime = source.Runtime;
            document.Connection = source.Connection;
        }

        return document;
    }

    /// <param name="content">已解析的文件内容；只有「从磁盘打开」时才有，用来还原文件头。</param>
    private ArcDocument CreateDocument(string title, string code, string? filePath, QueryDocument? content = null)
    {
        var document = new ArcDocument(
            _compiler,
            _sessionFactory,
            _executionOptions,
            _post,
            title,
            code,
            onSelect: Select,
            onClose: CloseAsync,
            settings: Settings,
            inspection: _inspection,
            debugFactory: _debugFactory,
            connections: _connections,
            aiFactory: _ai is null ? null : _ai.CreatePanel,
            restorer: _restorer,
            semantic: _semantic,
            inlineCompletion: _inlineCompletion);

        if (filePath is not null)
        {
            document.LoadFile(
                filePath,
                code,
                content is not null && content.HadHeader ? content.Header : null);
        }

        Documents.Add(document);
        RaiseDocumentCountChanged();
        SelectedDocument = document;
        return document;
    }
}
