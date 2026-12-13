using System.Text;
using System.Xml;
using System.Xml.Linq;
using LinqCode.Abstractions.Execution;
using LinqCode.Abstractions.Semantic;
using LinqCode.Core.Queries;
using LinqCode.Runtime.Compilation;
using LinqCode.Runtime.Semantic.Completion;
using LinqCode.Runtime.Semantic.Definition;
using LinqCode.Runtime.Semantic.Signature;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.FindSymbols;
using Microsoft.CodeAnalysis.Formatting;
using Microsoft.CodeAnalysis.Text;

namespace LinqCode.Runtime.Semantic;

public sealed partial class RoslynSemanticService
{
    private SemanticContext GetContext(DocumentSnapshot snapshot, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        // 编译构建移出锁：锁内重建（引用收集数百次文件探测 + ParseText + 建编译）
        // 会让诊断/补全/悬停全部串行阻塞在 _gate 上。锁只保护缓存字段，
        // 构建完成后双检——另一个线程可能已经为同一快照建好上下文。
        lock (_gate)
        {
            if (_last is { } cached && cached.Matches(snapshot))
            {
                return cached;
            }
        }

        var options = snapshot.EffectiveOptions;
        var generated = ScriptQueryGenerator.TryGenerate(snapshot.Document, MappedPath, out var script)
            ? script
            : WrapperGenerator.Generate(snapshot.Document, MappedPath);
        var references = ResolveReferences(options);
        var parseOptions = new CSharpParseOptions(
            LanguageVersion.Preview,
            kind: generated.IsScript ? SourceCodeKind.Script : SourceCodeKind.Regular,
            preprocessorSymbols: options.Defines);
        var tree = CSharpSyntaxTree.ParseText(
            generated.Source,
            parseOptions,
            path: MappedPath,
            encoding: Encoding.UTF8,
            cancellationToken: cancellationToken);
        var compilation = CSharpCompilation.Create(
            "LpSemantic",
            new[] { tree },
            references,
            new CSharpCompilationOptions(
                generated.IsScript ? OutputKind.ConsoleApplication : OutputKind.DynamicallyLinkedLibrary,
                scriptClassName: generated.IsScript ? ScriptQueryGenerator.ScriptClassName : null,
                optimizationLevel: options.Optimize ? OptimizationLevel.Release : OptimizationLevel.Debug,
                nullableContextOptions: NullableContextOptions.Enable,
                allowUnsafe: true,
                concurrentBuild: true));

        var context = new SemanticContext(snapshot, options, generated, compilation, tree);
        lock (_gate)
        {
            // 双检：并发构建同一快照时保留先入库者，避免互相覆盖。
            if (_last is { } cached && cached.Matches(snapshot))
            {
                return cached;
            }

            _last = context;
        }

        return context;
    }

    /// <summary>
    /// 语义分析用的引用集合：与 <see cref="RoslynQueryCompiler"/> 保持同一套规则。
    /// </summary>
    /// <remarks>
    /// 【为什么必须问运行时版本】编译走的是"选中版本的引用包"，语义服务若一直用宿主运行时的引用，
    /// 会出现"能编译通过但编辑器一路红线"（或在旧版本上把新 API 当成可用）的分裂。
    /// 用户选了 .NET 8，诊断/补全/悬停就必须也按 .NET 8 的 API 面来算。
    /// <para>
    /// 本机没有对应引用包时静默回退到宿主引用：这与编译器的行为一致，至少两者不会互相矛盾。
    /// </para>
    /// </remarks>
    private static IReadOnlyList<MetadataReference> ResolveReferences(CompileOptions options)
    {
        var pack = RuntimeReferencePacks.TryLoad(options.RuntimeVersion);
        var extra = ReferenceResolver.Resolve(options, out _, includePlatformReferences: pack is null);
        if (pack is null)
        {
            return extra;
        }

        var combined = new List<MetadataReference>(pack.Count + extra.Count);
        combined.AddRange(pack);
        combined.AddRange(extra);
        return combined;
    }

    private static Document CreateWorkspaceDocument(SemanticContext context)
    {
        var workspace = new AdhocWorkspace();
        var projectId = ProjectId.CreateNewId();
        var documentId = DocumentId.CreateNewId(projectId);
        var solution = workspace.CurrentSolution
            .AddProject(projectId, "LpSemantic", "LpSemantic", LanguageNames.CSharp)
            .WithProjectCompilationOptions(projectId, context.Compilation.Options)
            .WithProjectParseOptions(projectId, context.Tree.Options)
            .AddMetadataReferences(projectId, context.Compilation.References)
            .AddDocument(documentId, MappedPath, SourceText.From(context.Generated.Source, Encoding.UTF8));

        return solution.GetDocument(documentId)
            ?? throw new InvalidOperationException("无法创建语义文档。");
    }

    private static int FindCodeStart(string generated)
    {
        var index = generated.IndexOf(LineDirective, StringComparison.Ordinal);
        if (index < 0)
        {
            throw new InvalidOperationException("生成的查询缺少 #line 映射。");
        }

        index = generated.IndexOf('\n', index);
        return index < 0 ? generated.Length : index + 1;
    }

    /// <summary>文档偏移 → 生成代码偏移（按 <c>#line</c> 行映射，见 <see cref="SemanticContext.ToGenerated"/>）。</summary>
    private static int ToGenerated(SemanticContext context, int offset) => context.ToGenerated(offset);

    private static bool OptionsEqual(CompileOptions left, CompileOptions right) =>
        left.Optimize == right.Optimize &&
        string.Equals(left.Language, right.Language, StringComparison.Ordinal) &&
        // 换运行时要重建上下文：引用包整个不同，沿用旧编译会让编辑器按旧 API 面报错。
        string.Equals(left.RuntimeVersion, right.RuntimeVersion, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(left.QueryDirectory, right.QueryDirectory, StringComparison.OrdinalIgnoreCase) &&
        left.Defines.SequenceEqual(right.Defines, StringComparer.Ordinal) &&
        left.AdditionalReferences.SequenceEqual(right.AdditionalReferences, StringComparer.OrdinalIgnoreCase);

    private sealed class SemanticContext
    {
        public SemanticContext(
            DocumentSnapshot snapshot,
            CompileOptions options,
            GeneratedQuery generated,
            CSharpCompilation compilation,
            SyntaxTree tree)
        {
            Snapshot = snapshot;
            Options = options;
            Generated = generated;
            Compilation = compilation;
            Tree = tree;
            CodeStart = FindCodeStart(generated.Source);
            _lineMap = LineMap.Build(generated.Source);
        }

        private readonly LineMap _lineMap;

        public DocumentSnapshot Snapshot { get; }

        public QueryDocument Document => Snapshot.Document;

        public CompileOptions Options { get; }

        public GeneratedQuery Generated { get; }

        public CSharpCompilation Compilation { get; }

        public SyntaxTree Tree { get; }

        public int CodeStart { get; }

        public int CodeEnd => CodeStart + Document.Code.Length;

        /// <summary>
        /// 文档偏移 → 生成代码偏移。
        /// </summary>
        /// <remarks>
        /// 【为什么不能直接用固定偏移】最朴素的写法是 <c>CodeStart + offset</c>，它假设"用户代码原样嵌在
        /// #line 区间起点之后"。纯语句/表达式查询确实如此，但**语句 + 类型声明混写**时，
        /// 包装器会把成员声明整段搬到生成类的末尾（各自带一条 <c>#line</c>），
        /// 此时固定偏移会指到别人的代码上——表现是悬停/补全/转到定义全部"偏了一段"，
        /// 而且只在混写查询里出现，极难定位。
        /// <para>
        /// 这里按 <c>#line</c> 的语义查表：指令的下一行就是文档第 N 行，其后逐行递增。
        /// 查不到（理论上不该发生）才回落到固定偏移。
        /// </para>
        /// </remarks>
        public int ToGenerated(int offset)
        {
            offset = Math.Clamp(offset, 0, Document.Code.Length);
            if (_lineMap.TryMap(offset, Document.Code, out var generated))
            {
                return generated;
            }

            return CodeStart + offset;
        }

        public bool Matches(DocumentSnapshot snapshot) =>
            ReferenceEquals(Snapshot.Document, snapshot.Document) &&
            OptionsEqual(Options, snapshot.EffectiveOptions);
    }
}
