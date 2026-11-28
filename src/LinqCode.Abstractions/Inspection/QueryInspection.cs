namespace LinqCode.Abstractions.Inspection;

/// <summary>一次编译产物的可浏览视图：类型/方法、IL、C# 1.0 风格伪代码与原生反汇编。</summary>
public sealed class QueryInspection
{
    public QueryInspection(string? assemblyPath, IReadOnlyList<InspectedType> types, IReadOnlyList<string>? notes = null)
    {
        AssemblyPath = assemblyPath;
        Types = types;
        Notes = notes ?? Array.Empty<string>();
    }

    public string? AssemblyPath { get; }

    public IReadOnlyList<InspectedType> Types { get; }

    public IReadOnlyList<string> Notes { get; }

    public bool IsEmpty => Types.Count == 0;

    public IEnumerable<InspectedMethod> AllMethods => Types.SelectMany(type => type.Methods);
}

public sealed class InspectedType
{
    public InspectedType(string fullName, string name, bool isCompilerGenerated, IReadOnlyList<InspectedMethod> methods)
    {
        FullName = fullName;
        Name = name;
        IsCompilerGenerated = isCompilerGenerated;
        Methods = methods;
    }

    public string FullName { get; }

    /// <summary>显示名（去掉命名空间与泛型参数后缀）。</summary>
    public string Name { get; }

    public bool IsCompilerGenerated { get; }

    public IReadOnlyList<InspectedMethod> Methods { get; }
}

public sealed class InspectedMethod
{
    public InspectedMethod(
        int metadataToken,
        string declaringTypeName,
        string name,
        string displayName,
        IReadOnlyList<IlLine> il,
        IReadOnlyList<CSharpLine> csharp)
    {
        MetadataToken = metadataToken;
        DeclaringTypeName = declaringTypeName;
        Name = name;
        DisplayName = displayName;
        Il = il;
        CSharp = csharp;
    }

    public int MetadataToken { get; }

    public string DeclaringTypeName { get; }

    public string Name { get; }

    /// <summary>与 demo 一致的标题，例如 <c>Point.get_X ()</c>。</summary>
    public string DisplayName { get; }

    public IReadOnlyList<IlLine> Il { get; }

    public IReadOnlyList<CSharpLine> CSharp { get; }
}

public sealed record IlLine(int Offset, string Text, string OpCode, string Operand);

/// <summary>伪代码行；IlOffset 用于与 IL/原生视图同步选中。</summary>
public sealed record CSharpLine(string Text, int? IlOffset);

public sealed record NativeInstruction(string Address, string Text, int IlOffsetHint);

public sealed record NativeInspectionRequest(string AssemblyPath, IReadOnlyList<int> MetadataTokens);

public sealed record NativeMethodDisassembly(
    int MetadataToken,
    string DisplayName,
    IReadOnlyList<NativeInstruction> Instructions,
    string? Error = null);

public sealed record NativeInspectionResult(
    IReadOnlyList<NativeMethodDisassembly> Methods,
    IReadOnlyList<string>? Notes = null);

/// <summary>结果区“IL+Native/Syntax”视图的数据来源。实现位于 LinqCode.Runtime。</summary>
public interface IQueryInspectionService
{
    QueryInspection Inspect(string assemblyPath);

    Task<NativeInspectionResult> InspectNativeAsync(
        string assemblyPath,
        IReadOnlyList<int> metadataTokens,
        CancellationToken cancellationToken);

    string DumpSyntax(string code);

    string DumpExpression(string code);

    SyntaxTreeSnapshot BuildSyntaxTree(string code);
}

/// <summary>
/// 语法树表格的一行：节点、标记或琐碎（Trivia）。
/// ParentIndex 为 -1 表示根行；Depth 从 0 开始，供缩进与折叠使用。
/// </summary>
public sealed record SyntaxRow(
    int Index,
    int ParentIndex,
    int Depth,
    string Kind,
    string PropertyName,
    int Start,
    int Length,
    string Text,
    bool IsToken,
    bool IsTrivia,
    bool IsMissing,
    int RawKind,
    int ChildCount)
{
    public int End => Start + Length;

    public bool HasChildren => ChildCount > 0;

    /// <summary>
    /// Roslyn 类型名（节点为 <c>XxxSyntax</c>）。标记与琐碎没有对应类型，保持空串。
    /// 表格与关系图优先显示该名称，与参考程序一致（<c>CompilationUnitSyntax</c> 而非 <c>CompilationUnit</c>）。
    /// </summary>
    public string TypeName { get; init; } = string.Empty;

    /// <summary>展示用种类：有类型名用类型名，否则回落到 <see cref="Kind"/>。</summary>
    public string DisplayKind => TypeName.Length == 0 ? Kind : TypeName;
}

/// <summary>Syntax 页签的完整行集合；行按先序排列，可据此还原层级。</summary>
public sealed record SyntaxTreeSnapshot(IReadOnlyList<SyntaxRow> Rows)
{
    public bool IsEmpty => Rows.Count == 0;

    /// <summary>行数超过上限被截断时为 true。</summary>
    public bool Truncated { get; init; }
}
