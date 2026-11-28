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

    public Task<IReadOnlyList<SourceRange>> FindReferencesAsync(
        DocumentSnapshot snapshot,
        int position,
        CancellationToken cancellationToken) =>
        Task.Run(() => FindReferencesAsyncCore(snapshot, position, cancellationToken), cancellationToken);

    public Task<IReadOnlyList<TypeMemberInfo>> GetMembersAsync(
        DocumentSnapshot snapshot,
        int position,
        CancellationToken cancellationToken) =>
        Task.Run(() => GetMembers(snapshot, position, cancellationToken), cancellationToken);

    public Task<IReadOnlyList<TextEdit>> FormatAsync(
        DocumentSnapshot snapshot,
        CancellationToken cancellationToken) =>
        Task.Run(() => FormatAsyncCore(snapshot, cancellationToken), cancellationToken);

    public Task<IReadOnlyList<CodeFixInfo>> GetCodeFixesAsync(
        DocumentSnapshot snapshot,
        int position,
        CancellationToken cancellationToken) =>
        Task.Run(() => GetCodeFixes(snapshot, position, cancellationToken), cancellationToken);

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

        var document = CreateWorkspaceDocument(context);
        var symbol = await ResolveSymbolAsync(context, document, position, cancellationToken).ConfigureAwait(false);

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

    private async Task<IReadOnlyList<SourceRange>> FindReferencesAsyncCore(
        DocumentSnapshot snapshot,
        int position,
        CancellationToken cancellationToken)
    {
        var context = GetContext(snapshot, cancellationToken);
        if (context.Document.Code.Length == 0)
        {
            return Array.Empty<SourceRange>();
        }

        var document = CreateWorkspaceDocument(context);
        var symbol = await ResolveSymbolAsync(context, document, position, cancellationToken).ConfigureAwait(false);
        if (symbol is null || symbol is INamespaceSymbol)
        {
            return Array.Empty<SourceRange>();
        }

        var referenced = await SymbolFinder
            .FindReferencesAsync(symbol, document.Project.Solution, cancellationToken)
            .ConfigureAwait(false);

        // 只要用户代码里的引用：生成源码的包装层（Program/Main 等）引用的是当前脚本的调用点，
        // 那些偏移换算回文档会重叠到同一行，展示出来只会是噪音。
        var ranges = new HashSet<SourceRange>();
        foreach (var reference in referenced)
        {
            foreach (var location in reference.Locations)
            {
                if (!location.Location.IsInSource)
                {
                    continue;
                }

                var span = location.Location.SourceSpan;
                if (span.Start < context.CodeStart || span.End > context.CodeEnd)
                {
                    continue;
                }

                ranges.Add(new SourceRange(span.Start - context.CodeStart, span.Length));
            }
        }

        return ranges.OrderBy(range => range.Start).ToList();
    }

    /// <summary>
    /// 列出光标所在类型的成员；光标不在类型里时退到脚本里第一个用户声明的类型。
    /// </summary>
    /// <remarks>
    /// 只收用户代码里的声明：包装器生成的方法（Main / Program 等）偏移映射不回文档，
    /// 列出来只会在跳转时落到错误位置。
    /// </remarks>
    private IReadOnlyList<TypeMemberInfo> GetMembers(
        DocumentSnapshot snapshot,
        int position,
        CancellationToken cancellationToken)
    {
        var context = GetContext(snapshot, cancellationToken);
        var code = context.Document.Code;
        if (code.Length == 0)
        {
            return Array.Empty<TypeMemberInfo>();
        }

        position = Math.Clamp(position, 0, code.Length - 1);
        var root = context.Tree.GetRoot(cancellationToken);
        var node = root.FindToken(ToGenerated(context, position)).Parent;
        if (node is null)
        {
            return Array.Empty<TypeMemberInfo>();
        }

        var declaration = node.AncestorsAndSelf().OfType<BaseTypeDeclarationSyntax>().FirstOrDefault()
            ?? root.DescendantNodes()
                .OfType<BaseTypeDeclarationSyntax>()
                .FirstOrDefault(candidate => DefinitionResolver.TryMapDeclaration(
                    context.Tree,
                    code,
                    context.CodeStart,
                    candidate,
                    cancellationToken,
                    out _));
        if (declaration is null)
        {
            return Array.Empty<TypeMemberInfo>();
        }

        var model = context.Compilation.GetSemanticModel(context.Tree);
        if (model.GetDeclaredSymbol(declaration, cancellationToken) is not INamedTypeSymbol type)
        {
            return Array.Empty<TypeMemberInfo>();
        }

        var members = new List<TypeMemberInfo>();
        foreach (var member in type.GetMembers())
        {
            if (member.IsImplicitlyDeclared)
            {
                continue;
            }

            // 属性/事件的访问器（get_Value、add_Changed…）是编译器合成的实现细节，
            // 用户只认属性和事件本身，列出来只会让人以为多了一个方法。
            if (member is IMethodSymbol { AssociatedSymbol: not null })
            {
                continue;
            }

            foreach (var reference in member.DeclaringSyntaxReferences)
            {
                var syntax = reference.GetSyntax(cancellationToken);
                if (syntax.SyntaxTree != context.Tree)
                {
                    continue;
                }

                if (!DefinitionResolver.TryMapDeclaration(
                        context.Tree,
                        code,
                        context.CodeStart,
                        syntax,
                        cancellationToken,
                        out var range))
                {
                    continue;
                }

                members.Add(new TypeMemberInfo(member.Name, SymbolText.KindName(member), range));
                break;
            }
        }

        return members.OrderBy(item => item.Range.Start).ToList();
    }

    /// <summary>把光标处解析成符号：重命名与查找引用共用，避免两条路径对"这是哪个符号"给出不同答案。</summary>
    private async Task<ISymbol?> ResolveSymbolAsync(
        SemanticContext context,
        Document document,
        int position,
        CancellationToken cancellationToken)
    {
        position = Math.Clamp(position, 0, context.Document.Code.Length - 1);
        var root = await document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false);
        var semanticModel = await document.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false);
        if (root is null || semanticModel is null)
        {
            return null;
        }

        var token = root.FindToken(ToGenerated(context, position));
        if (token.Parent is null)
        {
            return null;
        }

        return semanticModel.GetSymbolInfo(token.Parent, cancellationToken).Symbol
            ?? semanticModel.GetDeclaredSymbol(token.Parent, cancellationToken);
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

    /// <summary>
    /// 光标处诊断的修复建议：只挑光标所在的那一条（或同一行的那一条），不把全文件的错误都列出来。
    /// </summary>
    private IReadOnlyList<CodeFixInfo> GetCodeFixes(
        DocumentSnapshot snapshot,
        int position,
        CancellationToken cancellationToken)
    {
        var context = GetContext(snapshot, cancellationToken);
        var code = context.Document.Code;
        if (code.Length == 0)
        {
            return Array.Empty<CodeFixInfo>();
        }

        position = Math.Clamp(position, 0, code.Length - 1);
        var generated = ToGenerated(context, position);
        var text = context.Tree.GetText(cancellationToken);
        var caretLine = text.Lines.GetLineFromPosition(generated).LineNumber;

        Diagnostic? target = null;
        foreach (var diagnostic in context.Compilation.GetDiagnostics(cancellationToken))
        {
            if (diagnostic.Location.SourceTree != context.Tree ||
                diagnostic.Id is not ("CS0103" or "CS0246" or "CS0168" or "CS0219" or "CS0414"))
            {
                continue;
            }

            var span = diagnostic.Location.SourceSpan;
            if (span.Start < context.CodeStart || span.End > context.CodeEnd)
            {
                continue;
            }

            if (generated >= span.Start && generated <= span.End)
            {
                target = diagnostic;
                break;
            }

            // 光标在行首/行尾时未必落在标识符内，同一行的诊断也算"这里的修复"。
            if (target is null && text.Lines.GetLineFromPosition(span.Start).LineNumber == caretLine)
            {
                target = diagnostic;
            }
        }

        if (target is null)
        {
            return Array.Empty<CodeFixInfo>();
        }

        var root = context.Tree.GetRoot(cancellationToken);
        return target.Id is "CS0168" or "CS0219" or "CS0414"
            ? RemoveUnusedVariableFix(context, root, target)
            : QualifyNameFixes(context, root, target, cancellationToken);
    }

    /// <summary>未解析的名字（CS0103/CS0246）：在引用程序集里找同名公开类型，给出换全限定名的编辑。</summary>
    private static IReadOnlyList<CodeFixInfo> QualifyNameFixes(
        SemanticContext context,
        SyntaxNode root,
        Diagnostic diagnostic,
        CancellationToken cancellationToken)
    {
        var span = diagnostic.Location.SourceSpan;
        var name = root.FindToken(span.Start).ValueText;
        if (string.IsNullOrEmpty(name))
        {
            return Array.Empty<CodeFixInfo>();
        }

        var fixes = new List<CodeFixInfo>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var reference in context.Compilation.References)
        {
            if (context.Compilation.GetAssemblyOrModuleSymbol(reference) is not IAssemblySymbol assembly)
            {
                continue;
            }

            // ponytail: 全命名空间树线性扫描，只在名字解析失败时发生，候选够 5 个即停；
            // 若以后大引用集上体感变慢，再按诊断消息里的命名空间预筛。
            foreach (var type in TypesNamed(assembly.GlobalNamespace, name, cancellationToken))
            {
                var qualified = type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
                if (!seen.Add(qualified))
                {
                    continue;
                }

                fixes.Add(new CodeFixInfo(
                    CodeFixKind.QualifyName,
                    qualified,
                    new[] { new TextEdit(span.Start - context.CodeStart, span.Length, qualified) }));

                if (fixes.Count >= 5)
                {
                    return fixes;
                }
            }
        }

        return fixes;
    }

    private static IEnumerable<INamedTypeSymbol> TypesNamed(
        INamespaceSymbol container,
        string name,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        foreach (var member in container.GetMembers(name))
        {
            if (member is INamedTypeSymbol type &&
                type.DeclaredAccessibility == Accessibility.Public &&
                type.TypeKind is TypeKind.Class or TypeKind.Struct or TypeKind.Interface or TypeKind.Enum or TypeKind.Delegate)
            {
                yield return type;
            }
        }

        foreach (var child in container.GetNamespaceMembers())
        {
            foreach (var type in TypesNamed(child, name, cancellationToken))
            {
                yield return type;
            }
        }
    }

    /// <summary>
    /// 未使用的变量（CS0168/CS0219/CS0414）：整行只有这条声明时连行尾一起删掉。
    /// 顶层非 var 声明会被包装器提升成静态字段，所以字段声明也走这里（CS0414）。
    /// </summary>
    private static IReadOnlyList<CodeFixInfo> RemoveUnusedVariableFix(
        SemanticContext context,
        SyntaxNode root,
        Diagnostic diagnostic)
    {
        var span = diagnostic.Location.SourceSpan;
        var statement = root.FindNode(span, getInnermostNodeForTie: true)
            .AncestorsAndSelf()
            .FirstOrDefault(node => node is LocalDeclarationStatementSyntax or FieldDeclarationSyntax);
        if (statement is null)
        {
            return Array.Empty<CodeFixInfo>();
        }

        var mapped = statement.GetLocation().GetMappedLineSpan();
        if (!mapped.HasMappedPath || !string.Equals(mapped.Path, MappedPath, StringComparison.Ordinal))
        {
            return Array.Empty<CodeFixInfo>();
        }

        var code = context.Document.Code;
        var statementStart = OffsetOf(code, mapped.StartLinePosition);
        var statementEnd = OffsetOf(code, mapped.EndLinePosition);
        if (statementStart < 0 || statementEnd < 0)
        {
            return Array.Empty<CodeFixInfo>();
        }

        var lineStart = code.LastIndexOf('\n', Math.Max(0, statementStart - 1)) + 1;
        var lineEnd = code.IndexOf('\n', statementEnd);
        if (lineEnd < 0)
        {
            lineEnd = code.Length;
        }

        var deleteStart = statementStart;
        var deleteEnd = statementEnd;
        if (string.IsNullOrWhiteSpace(code[lineStart..statementStart]) &&
            string.IsNullOrWhiteSpace(code[statementEnd..lineEnd]))
        {
            // 独占一行：把换行一起删掉，避免留下一行空白。
            deleteStart = lineStart;
            deleteEnd = Math.Min(lineEnd + 1, code.Length);
        }

        var detail = root.FindToken(span.Start).ValueText;
        return new[]
        {
            new CodeFixInfo(
                CodeFixKind.RemoveUnusedVariable,
                detail,
                new[] { new TextEdit(deleteStart, deleteEnd - deleteStart, string.Empty) }),
        };
    }

    /// <summary>把"行号 + 列号"换算成字符串偏移；行号越界返回 -1。</summary>
    private static int OffsetOf(string code, LinePosition position)
    {
        var line = 0;
        var offset = 0;
        while (line < position.Line && offset < code.Length)
        {
            var newline = code.IndexOf('\n', offset);
            if (newline < 0)
            {
                return -1;
            }

            offset = newline + 1;
            line++;
        }

        if (line != position.Line)
        {
            return -1;
        }

        return Math.Min(offset + position.Character, code.Length);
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
