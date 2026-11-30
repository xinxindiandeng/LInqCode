using System.Text;
using LinqCode.Abstractions.Execution;
using LinqCode.Abstractions.Storage;
using LinqCode.Core.Queries;
using LinqCode.Core.Text;

namespace LinqCode.Runtime.QueryFiles;

/// <summary>
/// 查询文件的读写服务。
/// </summary>
/// <remarks>
/// 「最近文件」那一整套（含读盘缓存、剪枝、并发写回）在 <c>QueryFileService.Recent.cs</c>，
/// 拆开是因为它是唯一需要仔细推理并发与失效顺序的部分，和这里的纯读写放在一起
/// 会让两者都难读。
/// </remarks>
public sealed partial class QueryFileService : IQueryFileService
{
    private readonly string _recentPath;
    private readonly int _recentLimit;

    /// <summary>最近文件列表上限在启动时注入（设置项 files.recentLimit），运行期不改。</summary>
    public QueryFileService(string recentPath, int recentLimit = 20)
    {
        _recentPath = recentPath;
        _recentLimit = Math.Max(1, recentLimit);
    }

    public QueryFileContent Open(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        var content = TextFile.Read(path);
        var parsed = QueryDocument.Parse(content.Text);
        var document = new QueryDocument(parsed.Header, parsed.Code, parsed.HadHeader, content.Info.NewLine, parsed.IsFileBasedApp);
        return new QueryFileContent(path, document);
    }

    public void Save(string path, QueryDocument document)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        ArgumentNullException.ThrowIfNull(document);

        TextFileInfo info;
        if (File.Exists(path))
        {
            info = TextFile.Read(path).Info;
        }
        else
        {
            info = new TextFileInfo(
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
                HasBom: false,
                LineEndings.Detect(document.Code),
                HasMixedLineEndings: false);
        }

        TextFile.Write(path, document.ToFileText(), info);
    }
}
