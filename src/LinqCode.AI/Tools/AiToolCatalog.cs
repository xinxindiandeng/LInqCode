using System.Text;
using LinqCode.Abstractions.Ai;
using LinqCode.Abstractions.Execution;
using LinqCode.Abstractions.Semantic;
using LinqCode.AI.Approval;
using LinqCode.AI.InlineEdit;
using Microsoft.Extensions.AI;

namespace LinqCode.AI.Tools;

/// <summary>
/// 把工作区能力映射为 MEAI 工具。所有结果截断；写脚本只生成提案，执行仍走宿主通道。
/// </summary>
public sealed partial class AiToolCatalog
{
    private readonly AiModuleOptions _options;
    private readonly IScriptWorkspace _workspace;
    private readonly ApprovalGate _approval;
    private readonly EditProposalService? _edits;
    private readonly ISemanticService? _semantic;
    private readonly IAiSchemaAccessor? _schema;
    private readonly IAiScriptRunner? _runner;
    private readonly IAiContextProvider? _context;
    private readonly IAiScriptLibrary? _library;
    private readonly IAiMemoryStore? _memory;
    private readonly IAiSkillCatalog? _skills;

    public AiToolCatalog(
        AiModuleOptions options,
        IScriptWorkspace workspace,
        ApprovalGate approval,
        EditProposalService? edits = null,
        ISemanticService? semantic = null,
        IAiSchemaAccessor? schema = null,
        IAiScriptRunner? runner = null,
        IAiContextProvider? context = null,
        IAiScriptLibrary? library = null,
        IAiMemoryStore? memory = null,
        IAiSkillCatalog? skills = null)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _workspace = workspace ?? throw new ArgumentNullException(nameof(workspace));
        _approval = approval ?? throw new ArgumentNullException(nameof(approval));
        _edits = edits;
        _semantic = semantic;
        _schema = schema;
        _runner = runner;
        _context = context;
        _library = library;
        _memory = memory;
        _skills = skills;
        Tools = BuildTools();
    }

    public IReadOnlyList<AITool> Tools { get; }
}