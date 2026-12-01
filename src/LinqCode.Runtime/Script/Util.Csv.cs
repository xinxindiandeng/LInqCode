using System.Data;
using System.Globalization;
using System.Text;
using LinqCode.Abstractions.Results;
using LinqCode.Abstractions.Storage;

namespace LINQPad;

public static partial class Util
{
    // CSV 导出：参考实现里 ToCsvString / WriteCsv 各有一族重载，覆盖「泛型序列 / DataTable」×
    // 「字符串 / 写盘 / 写流」×「当前文化 / 固定文化」×「列过滤」。
    /// <summary>把一组对象导成 CSV 文本（含表头，行尾固定 CRLF）。</summary>
    /// <remarks>
    /// 列名取元素的公开属性与字段（见 <see cref="ScriptMembers.Names"/>）。
    /// 行尾用 <c>\r\n</c> 而不是 <see cref="Environment.NewLine"/>：同一份脚本在 Windows 与
    /// Linux 上导出的文件应当逐字节相同，否则「拿导出结果做 diff」这类测试会在 CI 上飘。
    /// </remarks>
    public static string ToCsvString<T>(IEnumerable<T> elements) =>
        ToCsvString(elements, useInvariantCulture: false, membersToInclude: null);

    /// <summary>导成 CSV 文本，只保留指定列（列序按 <paramref name="membersToInclude"/> 给出的顺序）。</summary>
    public static string ToCsvString<T>(IEnumerable<T> elements, string[]? membersToInclude) =>
        ToCsvString(elements, useInvariantCulture: false, membersToInclude);

    /// <summary>导成 CSV 文本。</summary>
    /// <param name="elements">数据源。</param>
    /// <param name="useInvariantCulture">
    /// 用固定文化格式化数值与日期。默认跟随当前文化 —— 与「在结果区看到的数字」一致；
    /// 要喂给别的程序解析时传 <see langword="true"/>，否则 <c>1,5</c>（德语区小数）会把列撑开。
    /// </param>
    /// <param name="membersToInclude">要导出的列；<see langword="null"/> 或空表示全部。</param>
    public static string ToCsvString<T>(
        IEnumerable<T> elements,
        bool useInvariantCulture,
        string[]? membersToInclude)
    {
        ArgumentNullException.ThrowIfNull(elements);

        var builder = new StringBuilder();
        // 统一用 InvariantCulture 的 StringWriter：文化已由 useInvariantCulture 决定，
        // 这里再叠一层当前文化会让 StringWriter 自己做的格式化又把小数点换回去。
        using var writer = new StringWriter(builder, CultureInfo.InvariantCulture);
        WriteRows(elements, writer, useInvariantCulture, membersToInclude);
        return builder.ToString();
    }

    /// <summary>把 <see cref="DataTable"/> 导成 CSV 文本。</summary>
    public static string ToCsvString(DataTable rows) =>
        ToCsvString(rows, useInvariantCulture: false, columnsToInclude: null);

    /// <summary>把 <see cref="DataTable"/> 导成 CSV 文本，只保留指定列。</summary>
    public static string ToCsvString(DataTable rows, string[]? columnsToInclude) =>
        ToCsvString(rows, useInvariantCulture: false, columnsToInclude);

    /// <summary>把 <see cref="DataTable"/> 导成 CSV 文本。</summary>
    public static string ToCsvString(DataTable rows, bool useInvariantCulture, string[]? columnsToInclude)
    {
        ArgumentNullException.ThrowIfNull(rows);

        var builder = new StringBuilder();
        using var writer = new StringWriter(builder, CultureInfo.InvariantCulture);
        WriteRows(rows, writer, useInvariantCulture, columnsToInclude);
        return builder.ToString();
    }

    /// <summary>把一组对象写成 CSV 文件（UTF-8，无 BOM，原子替换）。</summary>
    /// <remarks>
    /// 走 <see cref="AtomicFile"/>：导出常常覆盖上一次的同名文件，写到一半失败会留下
    /// 「前半份新数据 + 后半份旧数据」的混合文件，比直接失败更难看。
    /// </remarks>
    public static void WriteCsv<T>(IEnumerable<T> elements, string filePath) =>
        WriteCsv(elements, filePath, useInvariantCulture: false, membersToInclude: null);

    /// <summary>把一组对象写成 CSV 文件，只保留指定列。</summary>
    public static void WriteCsv<T>(IEnumerable<T> elements, string filePath, string[]? membersToInclude) =>
        WriteCsv(elements, filePath, useInvariantCulture: false, membersToInclude);

    /// <summary>把一组对象写成 CSV 文件。</summary>
    public static void WriteCsv<T>(
        IEnumerable<T> elements,
        string filePath,
        bool useInvariantCulture,
        string[]? membersToInclude)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        AtomicFile.WriteAllText(filePath, ToCsvString(elements, useInvariantCulture, membersToInclude));
    }

    /// <summary>把一组对象写进一个已有的 <see cref="TextWriter"/>。</summary>
    public static void WriteCsv<T>(IEnumerable<T> elements, TextWriter writer, string[]? membersToInclude) =>
        WriteCsv(elements, writer, useInvariantCulture: false, membersToInclude);

    /// <summary>把一组对象写进一个已有的 <see cref="TextWriter"/>。</summary>
    /// <remarks>不关 writer：调用方可能接着写别的段落，这与参考实现一致。</remarks>
    public static void WriteCsv<T>(
        IEnumerable<T> elements,
        TextWriter writer,
        bool useInvariantCulture,
        string[]? membersToInclude)
    {
        ArgumentNullException.ThrowIfNull(writer);
        WriteRows(elements, writer, useInvariantCulture, membersToInclude);
    }

    /// <summary>把 <see cref="DataTable"/> 写成 CSV 文件（UTF-8，无 BOM，原子替换）。</summary>
    public static void WriteCsv(DataTable rows, string filePath) =>
        WriteCsv(rows, filePath, useInvariantCulture: false, columnsToInclude: null);

    /// <summary>把 <see cref="DataTable"/> 写成 CSV 文件，只保留指定列。</summary>
    public static void WriteCsv(DataTable rows, string filePath, string[]? columnsToInclude) =>
        WriteCsv(rows, filePath, useInvariantCulture: false, columnsToInclude);

    /// <summary>把 <see cref="DataTable"/> 写成 CSV 文件。</summary>
    public static void WriteCsv(
        DataTable rows,
        string filePath,
        bool useInvariantCulture,
        string[]? columnsToInclude)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        AtomicFile.WriteAllText(filePath, ToCsvString(rows, useInvariantCulture, columnsToInclude));
    }

    /// <summary>把 <see cref="DataTable"/> 写进一个已有的 <see cref="TextWriter"/>。</summary>
    public static void WriteCsv(DataTable rows, TextWriter writer, string[]? columnsToInclude) =>
        WriteCsv(rows, writer, useInvariantCulture: false, columnsToInclude);

    /// <summary>把 <see cref="DataTable"/> 写进一个已有的 <see cref="TextWriter"/>。</summary>
    public static void WriteCsv(
        DataTable rows,
        TextWriter writer,
        bool useInvariantCulture,
        string[]? columnsToInclude)
    {
        ArgumentNullException.ThrowIfNull(writer);
        WriteRows(rows, writer, useInvariantCulture, columnsToInclude);
    }

    /// <summary>泛型序列的核心：先把枚举器推进一格拿首个元素定列，再一边枚举一边写。</summary>
    /// <remarks>
    /// 【为什么不一上来就 <c>elements.First()</c>】那会把惰性序列执行两遍：
    /// 一次为拿首元素、一次为写数据。对「每次枚举都查一次数据库」的序列，
    /// 导出的数据与查询结果会对不上（甚至两次查到的行数不同）。
    /// </remarks>
    private static void WriteRows<T>(
        IEnumerable<T> elements,
        TextWriter writer,
        bool useInvariantCulture,
        string[]? membersToInclude)
    {
        var culture = useInvariantCulture ? CultureInfo.InvariantCulture : CultureInfo.CurrentCulture;

        using var enumerator = elements.GetEnumerator();
        if (!enumerator.MoveNext())
        {
            return;
        }

        var type = ResolveElementType(typeof(T), enumerator.Current);
        if (type is null)
        {
            return;
        }

        var names = ScriptMembers.Filter(
            ScriptMembers.Names(type),
            membersToInclude is { Length: > 0 } ? membersToInclude : null);
        if (names.Count == 0)
        {
            // 没有任何可读成员（比如一串 int）：导出一堆空行没有意义。
            // 参考实现在这种输入上同样给空结果，而不是「行数正确、每行都空」。
            return;
        }

        WriteHeader(writer, names);

        do
        {
            var element = enumerator.Current;
            writer.Write(RowValues(
                names,
                name => element is null ? string.Empty : ScriptMembers.ToText(ScriptMembers.ValueOf(element, name), culture)));
        }
        while (enumerator.MoveNext());
    }

    /// <summary><see cref="DataTable"/> 的核心：列名来自 <see cref="DataTable.Columns"/>。</summary>
    private static void WriteRows(
        DataTable rows,
        TextWriter writer,
        bool useInvariantCulture,
        string[]? columnsToInclude)
    {
        var culture = useInvariantCulture ? CultureInfo.InvariantCulture : CultureInfo.CurrentCulture;
        var all = rows.Columns.Cast<DataColumn>().Select(column => column.ColumnName).ToArray();
        var names = ScriptMembers.Filter(all, columnsToInclude);
        if (names.Count == 0)
        {
            return;
        }

        WriteHeader(writer, names);

        foreach (DataRow row in rows.Rows)
        {
            writer.Write(RowValues(
                names,
                name => ScriptMembers.ToText(rows.Columns.Contains(name) ? row[name] : null, culture)));
        }
    }

    /// <summary>写表头行（列名同样按 RFC 4180 转义：列名里带逗号是合法的）。</summary>
    private static void WriteHeader(TextWriter writer, IReadOnlyList<string> names) =>
        writer.Write(RowValues(names, name => name));

    /// <summary>把一行按 RFC 4180 拼出来并收尾（CRLF）。</summary>
    private static string RowValues(IReadOnlyList<string> names, Func<string, string> valueOf)
    {
        var builder = new StringBuilder();
        for (var index = 0; index < names.Count; index++)
        {
            if (index > 0)
            {
                builder.Append(',');
            }

            Csv.AppendField(builder, valueOf(names[index]));
        }

        builder.Append("\r\n");
        return builder.ToString();
    }

    /// <summary>推断「一行」的类型：泛型参数能定就用它，定不了（<c>object</c>/接口）看首个实例。</summary>
    /// <remarks>
    /// <c>IEnumerable&lt;object&gt;</c> 与 <c>IEnumerable&lt;dynamic&gt;</c> 都必须走运行时类型，
    /// 否则列名会退化成 <c>object</c> 自己的那几个成员（一个都没有），导出一个只有空行的文件。
    /// </remarks>
    private static Type? ResolveElementType(Type declared, object? first)
    {
        var usable = declared != typeof(object)
                     && declared != typeof(ValueType)
                     && !declared.IsInterface
                     && !declared.IsAbstract;
        return usable ? declared : first?.GetType();
    }
}
