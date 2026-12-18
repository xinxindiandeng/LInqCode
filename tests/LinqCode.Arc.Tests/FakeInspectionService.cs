using LinqCode.Abstractions.Inspection;

namespace LinqCode.Arc.Tests;

/// <summary>
/// 检查服务（Roslyn / Cecil 那一侧）的测试替身。
/// </summary>
/// <remarks>
/// 真实现要 Roslyn 编译 + 反编译真实产物，慢且脆；这里的用例想钉的是
/// 「模型怎么用这些数据」（排序、同步选中、语法树的折叠与搜索），
/// 所以直接把数据喂进去。
/// </remarks>
internal sealed class FakeInspectionService : IQueryInspectionService
{
    public QueryInspection? Inspection { get; set; }

    public NativeInspectionResult Native { get; set; } = new([]);

    public SyntaxTreeSnapshot Snapshot { get; set; } = new([]);

    public string Expression { get; set; } = string.Empty;

    public int InspectCalls { get; private set; }

    public int DumpExpressionCalls { get; private set; }

    public int BuildSyntaxTreeCalls { get; private set; }

    /// <summary>非空时表达式解析抛出它：模拟首次失败、重试成功。</summary>
    public Exception? DumpExpressionError { get; set; }

    /// <summary>非空时语法树解析抛出它：模拟失败后再次切页必须重试。</summary>
    public Exception? BuildSyntaxTreeError { get; set; }

    public QueryInspection Inspect(string assemblyPath)
    {
        InspectCalls++;
        return Inspection ?? new QueryInspection(assemblyPath, []);
    }

    public Task<NativeInspectionResult> InspectNativeAsync(
        string assemblyPath,
        IReadOnlyList<int> metadataTokens,
        CancellationToken cancellationToken) => Task.FromResult(Native);

    public string DumpSyntax(string code) => string.Empty;

    public string DumpExpression(string code)
    {
        DumpExpressionCalls++;
        if (DumpExpressionError is not null)
        {
            throw DumpExpressionError;
        }

        return Expression;
    }

    public SyntaxTreeSnapshot BuildSyntaxTree(string code)
    {
        BuildSyntaxTreeCalls++;
        if (BuildSyntaxTreeError is not null)
        {
            throw BuildSyntaxTreeError;
        }

        return Snapshot;
    }

    /// <summary>
    /// 造一棵四行的小树：
    /// <c>编译单元 → 语句(带子节点) → 标记</c>，另有第二棵 <c>语句</c> 作兄弟。
    /// 足够验证「折叠跳过子树」「搜索带上祖先链」「按种类过滤」三件事。
    /// </summary>
    public static SyntaxTreeSnapshot SmallTree() => new(
    [
        Row(0, -1, 0, "CompilationUnitSyntax", string.Empty, 0, 40, "code", childCount: 2),
        Row(1, 0, 1, "ExpressionStatementSyntax", "Statement", 0, 20, "a + b", childCount: 2),
        Row(2, 1, 2, "IdentifierNameSyntax", "Expression", 0, 1, "a", childCount: 0),
        Row(3, 1, 2, "IdentifierToken", "OperatorToken", 2, 1, "+", childCount: 0, isToken: true),
        Row(4, 0, 1, "ExpressionStatementSyntax", "Statement", 22, 18, "c", childCount: 1),
        Row(5, 4, 2, "CommentTrivia", "LeadingTrivia", 16, 6, "// 注释", childCount: 0, isTrivia: true, isMissing: false),
    ]);

    private static SyntaxRow Row(
        int index,
        int parent,
        int depth,
        string kind,
        string property,
        int start,
        int length,
        string text,
        int childCount,
        bool isToken = false,
        bool isTrivia = false,
        bool isMissing = false) =>
        new(index, parent, depth, kind, property, start, length, text, isToken, isTrivia, isMissing, 0, childCount)
        {
            TypeName = isToken || isTrivia ? string.Empty : kind,
        };

    /// <summary>造一个方法：IL 偏移 0/5/9，伪代码挂在 0 与 5 上（模拟语句起始地址）。</summary>
    public static InspectedMethod Method(string typeName, string name, int token) => new(
        token,
        typeName,
        name,
        $"{typeName}.{name} ()",
        [new IlLine(0, "IL_0000", "nop", string.Empty), new IlLine(5, "IL_0005", "call", "M()"), new IlLine(9, "IL_0009", "ret", string.Empty)],
        [new CSharpLine("var x = M();", 0), new CSharpLine("return x;", 5)]);

    /// <summary>用户类型在前、编译器生成类型在后，用来验证「默认别选到闭包类」。</summary>
    public static QueryInspection TwoTypes(string assemblyPath = "query.dll") => new(
        assemblyPath,
        [
            new InspectedType("LpGenerated.Closure", "Closure", isCompilerGenerated: true, [Method("LpGenerated.Closure", "b__0_0", 100)]),
            new InspectedType("LpGenerated.QueryRunner", "QueryRunner", isCompilerGenerated: false, [Method("LpGenerated.QueryRunner", "Run", 200)]),
        ]);
}
