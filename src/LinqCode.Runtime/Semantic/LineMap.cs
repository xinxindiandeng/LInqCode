using System.Globalization;

namespace LinqCode.Runtime.Semantic;

/// <summary>
/// 生成代码的行号表：把"文档行号"换算到"生成代码里的行号"。
/// </summary>
/// <remarks>
/// 【存在的理由】包装器不只是在用户代码外面套壳，它还会**重排**：语句 + 类型声明混写时，
/// 成员被搬到生成类的末尾、语句留在方法体里，各自带一条 <c>#line</c>。
/// 于是"生成偏移 - 用户代码起点"这种固定偏移只能对上一部分代码，另一部分会指到别人身上。
/// <para>
/// 这里按 C# 预处理器语义建表：<c>#line N</c> 的**下一行**是文档第 N 行，其后逐行递增；
/// <c>#line default</c> 结束映射。生成文件通常只有几百行，建表开销可以忽略。
/// </para>
/// </remarks>
internal sealed class LineMap
{
    private readonly string _generated;
    private readonly int[] _lineStarts;

    /// <summary>文档行号（1 起）→ 生成代码中的行下标（0 起）。</summary>
    private readonly Dictionary<int, int> _documentToGenerated;

    private LineMap(string generated, int[] lineStarts, Dictionary<int, int> documentToGenerated)
    {
        _generated = generated;
        _lineStarts = lineStarts;
        _documentToGenerated = documentToGenerated;
    }

    /// <summary>扫描一遍生成代码，记下每行起始与 <c>#line</c> 映射。</summary>
    public static LineMap Build(string generated)
    {
        var starts = new List<int>(generated.Length / 24 + 16);
        var documentToGenerated = new Dictionary<int, int>(starts.Capacity);
        var offset = 0;
        var generatedLine = 0;
        var pendingDocumentLine = 0;
        var documentLine = 0;

        while (offset <= generated.Length)
        {
            starts.Add(offset);

            var newline = generated.IndexOf('\n', offset);
            var lineEnd = newline < 0 ? generated.Length : newline;
            var line = generated.AsSpan(offset, lineEnd - offset);
            if (!line.IsEmpty && line[^1] == '\r')
            {
                line = line[..^1];
            }

            if (line.StartsWith("#line ", StringComparison.Ordinal))
            {
                var spec = line[6..].Trim();
                var space = spec.IndexOf(' ');
                var digits = space > 0 ? spec[..space] : spec;

                // `#line default` / `#line hidden` 的 digits 不是数字，解析失败即视为结束映射。
                pendingDocumentLine =
                    int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var mapped) && mapped > 0
                        ? mapped
                        : 0;
                documentLine = 0;
            }
            else
            {
                if (pendingDocumentLine > 0)
                {
                    documentLine = pendingDocumentLine;
                    pendingDocumentLine = 0;
                }
                else if (documentLine > 0)
                {
                    documentLine++;
                }

                if (documentLine > 0)
                {
                    // 同一文档行可能出现多次（理论上不会），保留第一次——那是语句本体。
                    documentToGenerated.TryAdd(documentLine, generatedLine);
                }
            }

            if (newline < 0)
            {
                break;
            }

            offset = newline + 1;
            generatedLine++;
        }

        // 哨兵：方便算最后一行的结束位置。
        starts.Add(generated.Length);
        return new LineMap(generated, starts.ToArray(), documentToGenerated);
    }

    /// <summary>把文档偏移换算成生成代码偏移；文档行没有映射时返回 false。</summary>
    public bool TryMap(int offset, string code, out int generated)
    {
        generated = 0;

        var documentLine = 1;
        var lineStart = 0;
        for (var index = 0; index < offset && index < code.Length; index++)
        {
            if (code[index] == '\n')
            {
                documentLine++;
                lineStart = index + 1;
            }
        }

        var column = offset - lineStart;
        if (column < 0 || !_documentToGenerated.TryGetValue(documentLine, out var generatedLine) ||
            generatedLine >= _lineStarts.Length - 1)
        {
            return false;
        }

        var start = _lineStarts[generatedLine];
        var end = _lineStarts[generatedLine + 1];

        // 生成行内容不含换行符；列号超出行尾时夹到行尾，别把位置指到下一行。
        var contentEnd = end;
        if (contentEnd > start && _generated[contentEnd - 1] == '\n')
        {
            contentEnd--;
        }

        if (contentEnd > start && _generated[contentEnd - 1] == '\r')
        {
            contentEnd--;
        }

        generated = Math.Min(start + column, Math.Max(start, contentEnd));
        return true;
    }
}
