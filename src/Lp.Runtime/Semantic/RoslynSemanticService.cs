using System.Text;
using System.Xml;
using System.Xml.Linq;
using Lp.Abstractions.Execution;
using Lp.Abstractions.Semantic;
using Lp.Core.Queries;
using Lp.Runtime.Compilation;
using Lp.Runtime.Semantic.Completion;
using Lp.Runtime.Semantic.Definition;
using Lp.Runtime.Semantic.Signature;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.FindSymbols;
using Microsoft.CodeAnalysis.Formatting;
using Microsoft.CodeAnalysis.Text;

namespace Lp.Runtime.Semantic;

/// <summary>基于 Roslyn 的语言服务：诊断、补全、悬停、重命名与格式化。</summary>
public sealed class RoslynSemanticService : ISemanticService
{
    private const string MappedPath = "query.linq";
    private const string LineDirective = "#line 1 \"query.linq\"";
    private readonly object _gate = new();
    private SemanticContext? _last;

    public Task<IReadOnlyList<DiagnosticInfo>> GetDiagnosticsAsync(
        DocumentSnapshot snapshot,
        CancellationToken cancellationToken) =>
        Task.Run(() => GetDiagnostics(snapshot, cancellationToken), cancellationToken);

    public Task<IReadOnlyList<CompletionItem>> GetCompletionsAsync(
        DocumentSnapshot snapshot,
        int caret,
        CancellationToken cancellationToken,
        CompletionMode mode = CompletionMode.Auto) =>
        Task.Run(() => GetCompletions(snapshot, caret, mode, cancellationToken), cancellationToken);

    public Task<QuickInfoResult?> GetQuickInfoAsync(
        DocumentSnapshot snapshot,
        int position,
        CancellationToken cancellationToken) =>
        Task.Run(() => GetQuickInfo(snapshot, position, cancellationToken), cancellationToken);

    public Task<SignatureHelp> GetSignatureHelpAsync(
        DocumentSnapshot snapshot,
        int caret,
        CancellationToken cancellationToken) =>
        Task.Run(() => GetSignatureHelp(snapshot, caret, cancellationToken), cancellationToken);

    public Task<DefinitionResult> GetDefinitionAsync(
        DocumentSnapshot snapshot,
        int position,
        CancellationToken cancellationToken) =>
        Task.Run(() => GetDefinition(snapshot, position, cancellationToken), cancellationToken);

    public Task<DefinitionResult> DescribeDeclarationAsync(
        DocumentSnapshot snapshot,
        string declarationId,
        CancellationToken cancellationToken) =>
        Task.Run(() => DescribeDeclaration(snapshot, declarationId, cancellationToken), cancellationToken);

    public Task<RenameResult> RenameAsync(
        DocumentSnapshot snapshot,
        int position,
        string newName,
        CancellationToken cancellationToken) =>
        Task.Run(() => RenameAsyncCore(snapshot, position, newName, cancellationToken), cancellationToken);

    public Task<IReadOnlyList<TextEdit>> FormatAsync(
        DocumentSnapshot snapshot,
        CancellationToken cancellationToken) =>
        Task.Run(() => FormatAsyncCore(snapshot, cancellationToken), cancellationToken);

    private IReadOnlyList<DiagnosticInfo> GetDiagnostics(DocumentSnapshot snapshot, CancellationToken cancellationToken)
    {
        var context = GetContext(snapshot, cancellationToken);
        var diagnostics = new List<DiagnosticInfo>();
        foreach (var diagnostic in context.Compilation.GetDiagnostics(cancellationToken))
        {
            if (diagnostic.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Hidden ||
                !diagnostic.Location.IsInSource)
            {
                continue;
            }

            var span = diagnostic.Location.GetMappedLineSpan();
            if (!span.HasMappedPath || !string.Equals(span.Path, MappedPath, StringComparison.Ordinal))
            {
                continue;
            }

            diagnostics.Add(DiagnosticMapper.Map(diagnostic));
        }

        return diagnostics;
    }

    private IReadOnlyList<CompletionItem> GetCompletions(
        DocumentSnapshot snapshot,
        int caret,
        CompletionMode mode,
        CancellationToken cancellationToken)
    {
        var context = GetContext(snapshot, cancellationToken);
        var code = context.Document.Code;
        caret = Math.Clamp(caret, 0, code.Length);

        var prefixStart = caret;
        while (prefixStart > 0 && IsIdentifierPart(code[prefixStart - 1]))
        {
            prefixStart--;
        }

        var prefix = code[prefixStart..caret];
        var position = ToGenerated(context, caret);
        var root = context.Tree.GetRoot(cancellationToken);

        var completionContext = CompletionContextAnalyzer.Analyze(root, position, prefix, prefixStart);
        if (completionContext.Suppressed)
        {
            return Array.Empty<CompletionItem>();
        }

        var model = context.Compilation.GetSemanticModel(context.Tree);
        return SymbolCompletionBuilder.Build(model, position, completionContext, caret, mode, cancellationToken);
    }

    /// <summary>参数提示：光标在实参列表里时给出"当前这一位要什么类型"。</summary>
    private SignatureHelp GetSignatureHelp(DocumentSnapshot snapshot, int caret, CancellationToken cancellationToken)
    {
        var context = GetContext(snapshot, cancellationToken);
        var code = context.Document.Code;
        if (code.Length == 0)
        {
            return SignatureHelp.Empty;
        }

        caret = Math.Clamp(caret, 0, code.Length);
        var model = context.Compilation.GetSemanticModel(context.Tree);
        return SignatureHelpBuilder.Build(model, ToGenerated(context, caret), context.CodeStart, cancellationToken);
    }

    /// <summary>转到定义：当前文档里有的给区间，元数据里的给声明骨架。</summary>
    private DefinitionResult GetDefinition(DocumentSnapshot snapshot, int position, CancellationToken cancellationToken)
    {
        var context = GetContext(snapshot, cancellationToken);
        var code = context.Document.Code;
        if (code.Length == 0)
        {
            return DefinitionResult.None;
        }

        position = Math.Clamp(position, 0, code.Length - 1);
        var model = context.Compilation.GetSemanticModel(context.Tree);
        return DefinitionResolver.Resolve(
            model,
            context.Tree,
            ToGenerated(context, position),
            code,
            context.CodeStart,
            cancellationToken);
    }

    /// <summary>按文档注释 ID 取一份声明视图（声明窗口里点成员行之后的第二次查询）。</summary>
    /// <remarks>
    /// 【为什么用文档注释 ID】它是 Roslyn 官方给的"可序列化符号标识"（<c>M:System.String.Trim(System.Char[])</c>），
    /// 能跨过 UI 与语义服务之间不引用 Roslyn 的那道边界，也能直接在当前编译的引用集合里反查回符号。
    /// 用"名字 + 参数个数"这类自造键会在重载、泛型构造和显式接口实现上错位。
    /// <para>
    /// 解析不到不视为错误：跨版本引用的 ID、被过滤器剔除的合成符号都可能拿到空，
    /// 上层表现就是"这一行点不动"，比弹一个报错对话框体面。
    /// </para>
    /// </remarks>
    private DefinitionResult DescribeDeclaration(
        DocumentSnapshot snapshot,
        string declarationId,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(declarationId))
        {
            return DefinitionResult.None;
        }

        var context = GetContext(snapshot, cancellationToken);
        var symbol = DocumentationCommentId.GetFirstSymbolForDeclarationId(declarationId, context.Compilation);
        return symbol is null ? DefinitionResult.None : DefinitionResolver.Describe(symbol);
    }

    private QuickInfoResult? GetQuickInfo(DocumentSnapshot snapshot, int position, CancellationToken cancellationToken)
    {
        var context = GetContext(snapshot, cancellationToken);
        var code = context.Document.Code;
        if (code.Length == 0)
        {
            return null;
        }

        position = Math.Clamp(position, 0, code.Length - 1);
        var root = context.Tree.GetRoot(cancellationToken);
        var token = root.FindToken(ToGenerated(context, position));
        if (token.Span.Length == 0 || token.SpanStart < context.CodeStart || token.Span.End > context.CodeEnd)
        {
            return null;
        }

        var model = context.Compilation.GetSemanticModel(context.Tree);
        var node = token.Parent;
        if (node is null)
        {
            return null;
        }

        var symbol = model.GetSymbolInfo(node, cancellationToken).Symbol
            ?? model.GetDeclaredSymbol(node, cancellationToken);

        if (symbol is null)
        {
            var typeInfo = model.GetTypeInfo(node, cancellationToken);
            symbol = typeInfo.Type ?? typeInfo.ConvertedType;
        }

        if (symbol is null)
        {
            return null;
        }

        return new QuickInfoResult(
            SymbolText.QuickInfoText(symbol),
            token.SpanStart - context.CodeStart,
            token.Span.Length,
            SymbolText.ExtractSummary(symbol),
            SymbolText.KindName(symbol),
            SymbolText.QualifiedName(symbol),
            SymbolText.Container(symbol),
            symbol.ContainingAssembly?.Name);
    }

    private async Task<RenameResult> RenameAsyncCore(
        DocumentSnapshot snapshot,
        int position,
        string newName,
        CancellationToken cancellationToken)
    {
        if (!SyntaxFacts.IsValidIdentifier(newName))
        {
            return RenameResult.Failure($"{newName} 不是有效的标识符。");
        }

        var context = GetContext(snapshot, cancellationToken);
        var code = context.Document.Code;
        if (code.Length == 0)
        {
            return RenameResult.Failure("当前位置没有可重命名的符号。");
        }

        position = Math.Clamp(position, 0, code.Length - 1);
        var document = CreateWorkspaceDocument(context);
        var root = await document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false);
        if (root is null)
        {
            return RenameResult.Failure("无法解析当前文档。");
        }

        var token = root.FindToken(ToGenerated(context, position));
        var semanticModel = await document.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false);
        if (semanticModel is null || token.Parent is null)
        {
            return RenameResult.Failure("当前位置没有可重命名的符号。");
        }

        var symbol = semanticModel.GetSymbolInfo(token.Parent, cancellationToken).Symbol
            ?? semanticModel.GetDeclaredSymbol(token.Parent, cancellationToken);

        if (symbol is null || symbol is INamespaceSymbol || symbol is ITypeParameterSymbol)
        {
            return RenameResult.Failure("当前位置没有可重命名的符号。");
        }

        if (symbol is IMethodSymbol { MethodKind: not MethodKind.Ordinary and not MethodKind.ReducedExtension })
        {
            return RenameResult.Failure("构造函数、访问器与运算符不支持重命名。");
        }

        if (!symbol.Locations.Any(location => location.IsInSource))
        {
            return RenameResult.Failure("只能重命名当前脚本中定义的符号。");
        }

        var spans = new HashSet<TextSpan>(symbol.Locations.Where(location => location.IsInSource).Select(location => location.SourceSpan));
        var referenced = await SymbolFinder
            .FindReferencesAsync(symbol, document.Project.Solution, cancellationToken)
            .ConfigureAwait(false);

        foreach (var reference in referenced)
        {
            foreach (var location in reference.Definition.Locations)
            {
                if (location.IsInSource)
                {
                    spans.Add(location.SourceSpan);
                }
            }

            foreach (var location in reference.Locations)
            {
                if (location.Location.IsInSource)
                {
                    spans.Add(location.Location.SourceSpan);
                }
            }
        }

        var edits = new List<TextEdit>();
        foreach (var span in spans.OrderBy(span => span.Start))
        {
            if (span.Start < context.CodeStart || span.End > context.CodeEnd)
            {
                continue;
            }

            edits.Add(new TextEdit(span.Start - context.CodeStart, span.Length, newName));
        }

        return edits.Count == 0
            ? RenameResult.Failure("没有找到可重命名的引用。")
            : new RenameResult(true, edits);
    }

    private async Task<IReadOnlyList<TextEdit>> FormatAsyncCore(
        DocumentSnapshot snapshot,
        CancellationToken cancellationToken)
    {
        var context = GetContext(snapshot, cancellationToken);
        if (context.Document.Code.Length == 0)
        {
            return Array.Empty<TextEdit>();
        }

        var document = CreateWorkspaceDocument(context);
        var formatted = await Formatter.FormatAsync(document, cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        var text = (await formatted.GetTextAsync(cancellationToken).ConfigureAwait(false)).ToString();
        var formattedCode = ExtractUserCode(text);
        // 格式化比较要用剥离 #: 指令后的代码：指令行在生成源码里是等长空格，
        // 若拿原始文本比较，会把 #: 行当成"需要替换"的差异，格式化一下就丢了指令。
        var originalCode = FileBasedAppDirectives.StripDirectives(context.Document.Code);

        if (string.Equals(formattedCode, originalCode, StringComparison.Ordinal))
        {
            return Array.Empty<TextEdit>();
        }

        var shared = Math.Min(formattedCode.Length, originalCode.Length);
        var prefix = 0;
        while (prefix < shared && formattedCode[prefix] == originalCode[prefix])
        {
            prefix++;
        }

        var suffix = 0;
        while (suffix < shared - prefix &&
               formattedCode[formattedCode.Length - 1 - suffix] == originalCode[originalCode.Length - 1 - suffix])
        {
            suffix++;
        }

        return new[]
        {
            new TextEdit(
                prefix,
                originalCode.Length - prefix - suffix,
                formattedCode[prefix..(formattedCode.Length - suffix)]),
        };
    }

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

    private static string ExtractUserCode(string generated)
    {
        var start = FindCodeStart(generated);
        var end = generated.IndexOf("#line default", start, StringComparison.Ordinal);
        if (end < 0)
        {
            return generated[start..];
        }

        var lineStart = generated.LastIndexOf('\n', Math.Max(0, end - 1)) + 1;
        if (lineStart > start)
        {
            end = lineStart;
        }

        var region = generated[start..end];
        if (region.EndsWith("\r\n", StringComparison.Ordinal))
        {
            return region[..^2];
        }

        return region.EndsWith('\n') ? region[..^1] : region;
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

    private static bool IsIdentifierPart(char value) =>
        char.IsLetterOrDigit(value) || value == '_' || value == '@';

    private static bool OptionsEqual(CompileOptions left, CompileOptions right) =>
        left.Optimize == right.Optimize &&
        string.Equals(left.Language, right.Language, StringComparison.Ordinal) &&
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
