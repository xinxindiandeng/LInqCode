using System.Text;
using System.Windows;
using Lp.Abstractions.Ai;
using Lp.Abstractions.Modules;
using Lp.Abstractions.Results;
using Lp.UI.Dialogs;

namespace Lp.UI.Shell;

/// <summary>AI 面板接线：Shell 只做端口适配，聊天/工具/提案校验都在 Lp.AI 内。</summary>
public sealed partial class MainViewModel
{
    private const int MaxAiRunSummaryChars = 20_000;

    private ShellScriptWorkspace? _aiWorkspace;
    private ShellScriptRunner? _aiRunner;
    private ShellAiSchemaAccessor? _aiSchema;
    private ShellAiContextProvider? _aiContext;
    private ShellAiScriptLibrary? _aiLibrary;
    private Func<IAiAssistant?>? _aiAssistant;
    private Func<IAiEditApplier?>? _aiEdits;
    private Func<IAiSettingsService?>? _aiSettings;
    private Func<IAiSkillCatalog?>? _aiSkills;
    private Func<IAiMemoryStore?>? _aiMemory;
    private Func<IAiChatSessionStore?>? _aiSessions;
    private Func<IAiMcpService?>? _aiMcp;
    private Func<IAiMcpSettingsService?>? _aiMcpSettings;
    private IModuleManager? _moduleManager;
    private AiAssistantDialog? _aiDialog;

    /// <summary>结果面板 AI 页签用的端口；窗口通过绑定把它交给每个 ResultsView。</summary>
    public AiPanelServices AiPanelServices { get; private set; } = new();

    private void InitializeAi(ShellServices services)
    {
        _aiWorkspace = services.Ai.ScriptWorkspace as ShellScriptWorkspace;
        _aiRunner = services.Ai.ScriptRunner as ShellScriptRunner;
        _aiSchema = services.Ai.SchemaAccessor as ShellAiSchemaAccessor;
        _aiContext = services.Ai.ContextProvider as ShellAiContextProvider;
        _aiLibrary = services.Ai.ScriptLibrary as ShellAiScriptLibrary;
        _aiAssistant = services.Ai.Assistant;
        _aiEdits = services.Ai.Edits;
        _aiSettings = services.Ai.Settings;
        _aiSkills = services.Ai.Skills;
        _aiMemory = services.Ai.Memory;
        _aiSessions = services.Ai.Sessions;
        _aiMcp = services.Ai.Mcp;
        _aiMcpSettings = services.Ai.McpSettings;
        _moduleManager = services.Extensions.ModuleManager;

        AiPanelServices = new AiPanelServices
        {
            Assistant = () => _aiAssistant?.Invoke(),
            Edits = () => _aiEdits?.Invoke(),
            Settings = () => _aiSettings?.Invoke(),
            Sessions = () => _aiSessions?.Invoke(),
            Context = _aiContext,
        };

        if (_aiWorkspace is not null)
        {
            _aiWorkspace.TabProvider = () => SelectedTab;
            _aiWorkspace.ApplyText = (tab, text) =>
            {
                tab.Code = text;
                tab.MarkDirty();
            };
        }

        if (_aiRunner is not null)
        {
            _aiRunner.Handler = RunForAiAsync;
        }

        if (_aiSchema is not null)
        {
            _aiSchema.ConnectionProvider = () => SelectedConnection;
        }

        if (_aiContext is not null)
        {
            _aiContext.SelectionProvider = () =>
                (Application.Current?.MainWindow as MainWindow)?.FindActiveEditor()?.GetAiSelection();
            _aiContext.ConnectionProvider = () => SelectedConnection;
            _aiContext.LastRunSummaryProvider = () =>
                SelectedTab is { Chunks.Count: > 0 } tab ? BuildAiRunResult(tab).Output : null;
            _aiContext.TitleProvider = () => SelectedTab?.Title;
        }

        if (_aiLibrary is not null)
        {
            _aiLibrary.DocumentsProvider = () => Tabs
                .Select(tab => new AiOpenDocument(
                    tab.FilePath ?? tab.QueryId,
                    tab.Title,
                    tab.Code.Length,
                    ReferenceEquals(tab, SelectedTab)))
                .ToList();
            _aiLibrary.DocumentReader = documentId => Tabs
                .FirstOrDefault(tab =>
                    string.Equals(tab.FilePath ?? tab.QueryId, documentId, StringComparison.Ordinal))
                ?.Code;
            _aiLibrary.SamplesDirectoryProvider = () => services.Core.SamplesDirectory;
        }
    }

    private async Task OpenAiAssistantAsync() => await OpenAiAssistantAsync(null).ConfigureAwait(true);

    /// <summary>打开 AI 助手；可选初始问题用于结果面板的快捷入口。</summary>
    public async Task OpenAiAssistantAsync(string? initialPrompt)
    {
        if (_aiDialog is not null)
        {
            _aiDialog.Activate();
            if (!string.IsNullOrWhiteSpace(initialPrompt))
            {
                _aiDialog.SubmitPrompt(initialPrompt);
            }

            return;
        }

        var assistant = _aiAssistant?.Invoke();
        if (assistant is null)
        {
            StatusText = _localizer["Dialog.AI.Unavailable"];
            return;
        }

        if (_moduleManager is not null)
        {
            await _moduleManager.ActivateEventAsync(
                new ActivationEvent(ActivationKind.Command, AiContract.OpenCommand),
                CancellationToken.None);
        }

        var dialog = new AiAssistantDialog(
            assistant,
            _aiEdits?.Invoke(),
            _aiSettings?.Invoke(),
            _aiSkills?.Invoke(),
            _aiMemory?.Invoke(),
            _aiSessions?.Invoke(),
            _aiContext,
            _aiMcp?.Invoke(),
            _aiMcpSettings?.Invoke(),
            initialPrompt)
        {
            Owner = Application.Current?.MainWindow,
        };
        dialog.Closed += (_, _) => _aiDialog = null;
        _aiDialog = dialog;
        dialog.Show();
    }

    /// <summary>AI 触发运行时复用当前标签页与运行编排，结果只回摘要，不回完整对象图。</summary>
    private async Task<AiScriptRunResult> RunForAiAsync(CancellationToken cancellationToken)
    {
        if (SelectedTab is not { } tab)
        {
            return new AiScriptRunResult(false, "当前没有打开的脚本。");
        }

        cancellationToken.ThrowIfCancellationRequested();
        using var registration = cancellationToken.Register(_run.CancelPending);
        if (IsRunning)
        {
            await _run.CancelAndRunAsync();
        }
        else
        {
            await _run.RunAsync();
        }

        return BuildAiRunResult(tab);
    }

    private static AiScriptRunResult BuildAiRunResult(QueryTabViewModel tab)
    {
        var text = new StringBuilder();
        var failed = false;
        foreach (var chunk in tab.Chunks)
        {
            switch (chunk.Kind)
            {
                case ResultPayloadKind.Error:
                    failed = true;
                    text.Append("[error] ")
                        .AppendLine(chunk.Error?.Message ?? chunk.Text ?? "unknown error");
                    break;
                case ResultPayloadKind.Grid when chunk.Grid is { } grid:
                    text.Append("[grid] rows=")
                        .Append(grid.TotalRows ?? grid.Rows.Count)
                        .Append(" columns=")
                        .AppendLine(string.Join(", ", grid.Columns));
                    foreach (var row in grid.Rows.Take(20))
                    {
                        text.AppendLine(string.Join(" | ", row.Select(cell => cell ?? "NULL")));
                    }

                    break;
                case ResultPayloadKind.Image:
                    text.AppendLine("[image]");
                    break;
                default:
                    if (!string.IsNullOrWhiteSpace(chunk.Text))
                    {
                        text.AppendLine(chunk.Text);
                    }

                    break;
            }
        }

        if (text.Length == 0)
        {
            text.AppendLine("(无输出)");
        }

        if (text.Length > MaxAiRunSummaryChars)
        {
            text.Length = MaxAiRunSummaryChars;
            text.Append('…');
        }

        return new AiScriptRunResult(!failed, text.ToString());
    }
}