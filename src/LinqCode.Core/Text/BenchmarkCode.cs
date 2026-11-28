namespace LinqCode.Core.Text;

/// <summary>「基准所选代码」的文本变换：把选中片段包进 <c>Util.Benchmark</c>。</summary>
public static class BenchmarkCode
{
    /// <summary>默认迭代次数：与 LINQPad 的「基准所选代码」一致，够稳定又不至于让用户等太久。</summary>
    public const int DefaultIterations = 1000;

    /// <summary>
    /// 把 <paramref name="selection"/> 包成可直接运行的一行入口。
    /// 选区为空时返回空串，由调用方给出「请先选中代码」的提示。
    /// </summary>
    public static string Wrap(string? selection, int iterations = DefaultIterations)
    {
        if (string.IsNullOrWhiteSpace(selection))
        {
            return string.Empty;
        }

        var code = selection.TrimEnd('\r', '\n');
        var indented = string.Join(
            "\n",
            code.Replace("\r\n", "\n", StringComparison.Ordinal)
                .Replace('\r', '\n')
                .Split('\n')
                .Select(line => line.Length == 0 ? string.Empty : "    " + line));

        return $"Util.Benchmark(() =>\n{{\n{indented}\n}}, {iterations}).Dump();";
    }
}
