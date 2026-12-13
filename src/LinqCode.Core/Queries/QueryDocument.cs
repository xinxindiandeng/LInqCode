using System.Xml;
using System.Xml.Linq;

namespace LinqCode.Core.Queries;

/// <summary>一个 .linq 脚本 = 头部元数据 + 原始代码正文。</summary>
public sealed class QueryDocument
{
    private static readonly char[] LineBreaks = ['\r', '\n'];

    public QueryDocument(
        QueryHeader header,
        string code,
        bool hadHeader = true,
        string? newLine = null,
        bool isFileBasedApp = false)
    {
        Header = header;
        Code = code;
        HadHeader = hadHeader;
        NewLine = newLine ?? DetectNewLine(code);
        IsFileBasedApp = isFileBasedApp;
    }

    public QueryHeader Header { get; }

    public string Code { get; }

    public bool HadHeader { get; }

    /// <summary>文件是否使用 .NET 10 File-Based App 的 <c>#:</c> 指令描述项目。</summary>
    public bool IsFileBasedApp { get; }

    /// <summary>原文件的主换行风格；新文件默认环境换行。</summary>
    public string NewLine { get; }

    public IReadOnlyList<string> Warnings => Header.Warnings;

    /// <summary>正文里内联 <c>#r "nuget:…"</c> 声明的包。</summary>
    /// <remarks>只读属性、不写回头部：保存时不会凭空多出 <c>&lt;NuGetReference&gt;</c>，用户的写法保持原样。</remarks>
    public IReadOnlyList<NuGetReference> InlineNuGetReferences => NuGetInlineDirectives.Parse(Code);

    /// <summary>实际要还原的包：头部声明 + 内联声明，同一个包以头部为准。</summary>
    public IReadOnlyList<NuGetReference> EffectiveNuGetReferences
    {
        get
        {
            var declared = Header.NuGetReferences;
            var inline = InlineNuGetReferences;
            if (inline.Count == 0)
            {
                return declared;
            }

            var result = new List<NuGetReference>(declared);
            var seen = new HashSet<string>(
                declared.Select(reference => reference.Id),
                StringComparer.OrdinalIgnoreCase);
            foreach (var reference in inline)
            {
                if (seen.Add(reference.Id))
                {
                    result.Add(reference);
                }
            }

            return result;
        }
    }

    public static QueryDocument Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var headerStart = XmlFragmentScanner.FindHeaderStart(text);
        if (headerStart < 0)
        {
            // 没有 XML 头部：可能是 .NET 10 File-Based App 的 .cs，把文件顶部的 #: 指令
            // 翻译成查询头部（#:package → NuGet 引用），其余指令记警告。
            var fileHeader = new QueryHeader();
            var directives = FileBasedAppDirectives.Parse(text);
            fileHeader.NuGetReferences.AddRange(directives.Packages);
            foreach (var warning in directives.Warnings)
            {
                fileHeader.AddWarning(warning);
            }

            var isFileBasedApp = directives.Packages.Count > 0 || directives.Warnings.Count > 0;
            return new QueryDocument(fileHeader, text, hadHeader: false, isFileBasedApp: isFileBasedApp);
        }

        var headerEnd = XmlFragmentScanner.FindHeaderEnd(text, headerStart);
        if (headerEnd < 0)
        {
            throw new QueryParseException("查询头部 XML 不完整。", 1, headerStart + 1);
        }

        var headerText = text[headerStart..headerEnd];
        XElement root;
        try
        {
            root = XElement.Parse(headerText, LoadOptions.PreserveWhitespace);
        }
        catch (XmlException ex)
        {
            var lineOffset = XmlFragmentScanner.LineOf(text, headerStart) - 1;
            throw new QueryParseException("查询头部 XML 解析失败。", ex.LineNumber + lineOffset, ex.LinePosition, ex);
        }

        var header = QueryHeader.Read(root);
        var bodyStart = ConsumeHeaderSeparator(text, headerEnd);
        var code = text[bodyStart..];
        var newLine = DetectNewLine(text);
        return new QueryDocument(header, code, hadHeader: true, newLine);
    }

    public string ToFileText()
    {
        // File-Based App 的配置就写在代码里，保存时不能再额外生成 XML 头部，否则一份配置两处来源。
        if (!HadHeader && (IsFileBasedApp || IsDefaultHeader()))
        {
            return Code;
        }

        var headerText = Header.Write().ToString();
        if (NewLine != "\n")
        {
            headerText = headerText.Replace("\n", NewLine, StringComparison.Ordinal);
        }

        return headerText + NewLine + NewLine + Code;
    }

    public QueryDocument WithCode(string code) => new(Header, code, HadHeader, NewLine, IsFileBasedApp);

    public QueryDocument WithHeader(QueryHeader header) => new(header, Code, hadHeader: true, NewLine, IsFileBasedApp);

    /// <summary>
    /// 执行选中用的派生文档：正文换成 <paramref name="selection"/>，文件头（引用 / NuGet / 连接）沿用整篇。
    /// </summary>
    /// <remarks>
    /// 选中片段通常没有 <c>Main</c>，所以在 Program 模式下把种类降级成语句块——否则编译器一定会报
    /// "找不到入口"。降级必须改副本：<see cref="Header"/> 可能与打开的文档共享实例，直接改会把
    /// 用户脚本的语言（以及已保存的 <c>#kind</c>）一起改掉。
    /// <para>两个前端都调这一处，避免 WPF 与 Arc 对"选中怎么跑"给出不同结论。</para>
    /// </remarks>
    public QueryDocument ForSelection(string selection)
    {
        var derived = WithCode(selection);
        var kind = Header.KindWasSpecified ? Header.Kind : QueryKindDetector.Detect(derived);
        if (kind != QueryKind.Program)
        {
            return derived;
        }

        var header = Header.Clone();
        header.SetKind(QueryKind.Statements);
        return derived.WithHeader(header);
    }

    private bool IsDefaultHeader()
    {
        var header = Header;
        return header.Kind == QueryKind.Expression
            && !header.KindWasSpecified
            && header.Name is null
            && header.Connection is null
            && header.References.Count == 0
            && header.GacReferences.Count == 0
            && header.NuGetReferences.Count == 0
            && header.Namespaces.Count == 0
            && header.RemoveNamespaces.Count == 0
            && !header.IncludePredicateBuilder
            && header.IncludeUncapsulator
            && !header.UseNoncollectibleLoadContext
            && !header.IncludeLinqToSql
            && !header.IncludeAspNet
            && !header.IncludeWinSdk
            && !header.DisableMyExtensions
            && !header.CopyLocal
            && !header.AutoDumpHeading
            && !header.CreateRuntimesFolder
            && header.RuntimeVersion is null
            && header.TransactionIsolationLevel is null
            && header.CommandLineArgs is null
            && header.Output is null
            && header.UnknownElements.Count == 0;
    }

    private static int ConsumeHeaderSeparator(string text, int headerEnd)
    {
        var index = headerEnd;
        // 头部结束标签所在行的换行不属于正文；随后最多再吞掉一个空行。
        var consumedLineBreak = false;
        while (index < text.Length)
        {
            if (text[index] == '\r')
            {
                index += index + 1 < text.Length && text[index + 1] == '\n' ? 2 : 1;
            }
            else if (text[index] == '\n')
            {
                index++;
            }
            else
            {
                break;
            }

            if (consumedLineBreak)
            {
                break;
            }

            consumedLineBreak = true;
        }

        return index;
    }

    private static string DetectNewLine(string text)
    {
        var crlf = text.IndexOf("\r\n", StringComparison.Ordinal);
        var lf = text.IndexOf('\n');
        var cr = text.IndexOf('\r');
        if (crlf >= 0 && (lf < 0 || crlf <= lf) && (cr < 0 || crlf <= cr))
        {
            return "\r\n";
        }

        if (lf >= 0 && (cr < 0 || lf < cr))
        {
            return "\n";
        }

        return cr >= 0 ? "\r" : Environment.NewLine;
    }
}
