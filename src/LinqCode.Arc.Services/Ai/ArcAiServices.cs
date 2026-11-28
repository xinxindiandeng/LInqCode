using System.Collections.ObjectModel;
using System.Text;
using LinqCode.Abstractions.Ai;
using LinqCode.Abstractions.Connections;
using LinqCode.Abstractions.Schema;
using LinqCode.Abstractions.Semantic;
using LinqCode.Arc.Localization;
using LinqCode.Arc.Services.Connections;
using LinqCode.Arc.Services.Documents;
using LinqCode.Arc.Services.Explorer;
using LinqCode.Arc.Services.Mvvm;
using LinqCode.Arc.Services.Results;
using LinqCode.Core.Queries;

namespace LinqCode.Arc.Services.Ai;

/// <summary>会话级密钥：只存在内存里，退出即失效；磁盘上永远只有 settings.json 里的引用。</summary>
public sealed class ArcSessionSecretStore : ISecretStore
{
    private readonly Dictionary<string, string> _values = new(StringComparer.Ordinal);
    private readonly object _gate = new();

    public bool IsAvailable => true;

    public Task SetAsync(string key, string secret, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentNullException.ThrowIfNull(secret);
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            _values[key] = secret;
        }

        return Task.CompletedTask;
    }

    public Task<string?> GetAsync(string key, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            return Task.FromResult(_values.TryGetValue(key, out var value) ? value : null);
        }
    }

    public Task DeleteAsync(string key, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            _values.Remove(key);
        }

        return Task.CompletedTask;
    }
}

/// <summary>当前标签页作为 AI 工作区；文本修改通过界面线程回写并照常标脏。</summary>
public sealed class ArcScriptWorkspace : IScriptWorkspace
{
    private readonly Func<ArcDocument?> _current;
    private readonly Action<Action> _post;

    public ArcScriptWorkspace(Func<ArcDocument?> current, Action<Action>? post = null)
    {
        _current = current ?? throw new ArgumentNullException(nameof(current));
        _post = post ?? (action => action());
    }

    /// <summary>取词：键存在用本地化文本，否则回退（与 <see cref="OutputPanelModel"/> 同一套路）。</summary>
    private static string Loc(string key, string fallback) => ArcLocalizationHub.Current?[key] ?? fallback;

    public DocumentSnapshot? Current =>
        _current() is { } document
            ? new DocumentSnapshot(QueryDocument.Parse(document.Code))
            : null;

    public string? DocumentId
    {
        get
        {
            var document = _current();
            return document is null ? null : DocumentIdOf(document);
        }
    }

    public int Version => _current()?.Revision ?? 0;

    public string ContentHash => AiContentHash.Compute(_current()?.Code ?? string.Empty);

    public event EventHandler? Changed;

    public Task ApplyTextAsync(string text, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(text);
        cancellationToken.ThrowIfCancellationRequested();
        var document = _current() ?? throw new InvalidOperationException(Loc("Ai.NoScript", "没有打开的脚本"));
        var completed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _post(() =>
        {
            try
            {
                document.Code = text;
                Changed?.Invoke(this, EventArgs.Empty);
                completed.SetResult(true);
            }
            catch (Exception exception)
            {
                completed.SetException(exception);
            }
        });
        return completed.Task;
    }

    internal static string DocumentIdOf(ArcDocument document) =>
        document.FilePath ?? $"{document.Title}#{document.GetHashCode():x8}";
}

/// <summary>把标签、连接与上次运行摘要收成 AI 的轻量上下文。</summary>
public sealed class ArcAiContextProvider : IAiContextProvider
{
    private readonly Func<ArcDocument?> _current;

    public ArcAiContextProvider(Func<ArcDocument?> current)
    {
        _current = current ?? throw new ArgumentNullException(nameof(current));
    }

    public Task<AiContextSnapshot> GetSnapshotAsync(
        bool includeSelection,
        bool includeLastRun,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var document = _current();
        if (document is null)
        {
            return Task.FromResult(new AiContextSnapshot(null, 0, null, null, null));
        }

        var lastRun = includeLastRun && document.HasResults
            ? $"{document.StatusText}；{document.ResultCountText}；{document.ElapsedText}".Trim('；', ' ')
            : null;
        return Task.FromResult(new AiContextSnapshot(
            ArcScriptWorkspace.DocumentIdOf(document),
            document.Revision,
            null,
            document.Connection?.Name,
            lastRun,
            document.Title));
    }
}

/// <summary>只读标签与内置示例；示例直接取资源管理器里已经装配好的样例。</summary>
public sealed class ArcScriptLibrary : IAiScriptLibrary
{
    private const int MaxSamples = 20;

    private readonly Func<IReadOnlyList<ArcDocument>> _documents;
    private readonly Func<ArcDocument?> _active;
    private readonly Func<IReadOnlyList<ArcSample>> _samples;

    public ArcScriptLibrary(
        Func<IReadOnlyList<ArcDocument>> documents,
        Func<ArcDocument?> active,
        Func<IReadOnlyList<ArcSample>> samples)
    {
        _documents = documents ?? throw new ArgumentNullException(nameof(documents));
        _active = active ?? throw new ArgumentNullException(nameof(active));
        _samples = samples ?? throw new ArgumentNullException(nameof(samples));
    }

    public Task<IReadOnlyList<AiOpenDocument>> ListOpenDocumentsAsync(
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var active = _active();
        IReadOnlyList<AiOpenDocument> documents = _documents()
            .Select(document => new AiOpenDocument(
                ArcScriptWorkspace.DocumentIdOf(document),
                document.Title,
                document.Code.Length,
                ReferenceEquals(document, active)))
            .ToArray();
        return Task.FromResult(documents);
    }

    public Task<string?> ReadDocumentAsync(string documentId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var document = _documents().FirstOrDefault(candidate =>
            string.Equals(
                ArcScriptWorkspace.DocumentIdOf(candidate),
                documentId,
                StringComparison.Ordinal));
        return Task.FromResult(document?.Code);
    }

    public Task<IReadOnlyList<AiSampleInfo>> SearchSamplesAsync(
        string query,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        IReadOnlyList<AiSampleInfo> matches = _samples()
            .Where(sample =>
                string.IsNullOrWhiteSpace(query) ||
                sample.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                sample.Description.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                sample.Code.Contains(query, StringComparison.OrdinalIgnoreCase))
            .Take(MaxSamples)
            .Select(sample => new AiSampleInfo(
                sample.Name,
                $"arc://samples/{sample.Name}",
                Encoding.UTF8.GetByteCount(sample.Code)))
            .ToArray();
        return Task.FromResult(matches);
    }

    public Task<string?> ReadSampleAsync(string name, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var sample = _samples().FirstOrDefault(candidate =>
            string.Equals(candidate.Name, name, StringComparison.OrdinalIgnoreCase));
        return Task.FromResult(sample?.Code);
    }
}

/// <summary>当前连接的 Schema 摘要：默认列根节点，点名表时展开列。</summary>
public sealed class ArcAiSchemaAccessor : IAiSchemaAccessor
{
    private const int MaxRoots = 120;
    private const int MaxColumns = 200;

    private readonly Func<ArcDocument?> _current;
    private readonly ArcConnectionService _connections;
    private readonly ArcSchemaService _schema;

    public ArcAiSchemaAccessor(
        Func<ArcDocument?> current,
        ArcConnectionService connections,
        ArcSchemaService schema)
    {
        _current = current ?? throw new ArgumentNullException(nameof(current));
        _connections = connections ?? throw new ArgumentNullException(nameof(connections));
        _schema = schema ?? throw new ArgumentNullException(nameof(schema));
    }

    /// <summary>取词：键存在用本地化文本，否则回退（与 <see cref="OutputPanelModel"/> 同一套路）。</summary>
    private static string Loc(string key, string fallback) => ArcLocalizationHub.Current?[key] ?? fallback;

    public async Task<string> GetSummaryAsync(string? table, CancellationToken cancellationToken)
    {
        var connection = _current()?.Connection ?? _connections.Connections.FirstOrDefault();
        if (connection is null)
        {
            return Loc("Ai.NoConnection", "当前没有选择连接。");
        }

        var roots = await _schema.LoadRootNodesAsync(connection, cancellationToken).ConfigureAwait(true);
        var text = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(table))
        {
            var target = roots.FirstOrDefault(node =>
                node.Name.Contains(table, StringComparison.OrdinalIgnoreCase) &&
                node.Kind is SchemaNodeKind.Table or SchemaNodeKind.View);
            if (target is null)
            {
                return ArcLocalizationHub.Current?.Format("Ai.TableNotFound", connection.Name, table)
                    ?? $"连接 {connection.Name} 中未找到表或视图：{table}";
            }

            text.Append(target.Kind).Append(' ').AppendLine(target.Name);
            var columns = await _schema
                .LoadChildrenAsync(connection, target, cancellationToken)
                .ConfigureAwait(true);
            foreach (var column in columns.Take(MaxColumns))
            {
                text.Append("  ").Append(column.Name);
                if (!string.IsNullOrWhiteSpace(column.Detail))
                {
                    text.Append(" : ").Append(column.Detail);
                }

                text.AppendLine();
            }

            return text.ToString();
        }

        text.AppendLine($"Connection: {connection.Name} ({connection.DriverId})");
        foreach (var root in roots.Take(MaxRoots))
        {
            text.Append(root.Kind).Append(' ').AppendLine(root.Name);
        }

        return text.ToString();
    }
}

/// <summary>复用壳层的运行编排执行当前标签，并把结果块压成一段可读摘要。</summary>
public sealed class ArcAiScriptRunner : IAiScriptRunner
{
    private const int MaxOutputChars = 8_000;

    private readonly Func<ArcDocument?> _current;
    private readonly Action<Action> _post;

    public ArcAiScriptRunner(Func<ArcDocument?> current, Action<Action>? post = null)
    {
        _current = current ?? throw new ArgumentNullException(nameof(current));
        _post = post ?? (action => action());
    }

    /// <summary>取词：键存在用本地化文本，否则回退（与 <see cref="OutputPanelModel"/> 同一套路）。</summary>
    private static string Loc(string key, string fallback) => ArcLocalizationHub.Current?[key] ?? fallback;

    public Task<AiScriptRunResult> RunAsync(CancellationToken cancellationToken)
    {
        var document = _current();
        if (document is null)
        {
            return Task.FromResult(new AiScriptRunResult(false, Loc("Ai.NoOpenScript", "当前没有打开的脚本。")));
        }

        var completed = new TaskCompletionSource<AiScriptRunResult>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        _post(async () =>
        {
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                await document.RunAsync().ConfigureAwait(true);
                var output = Summarize(document);
                completed.SetResult(document.HasError
                    ? new AiScriptRunResult(false, output, AiErrorCodes.ToolFailed)
                    : new AiScriptRunResult(true, output));
            }
            catch (OperationCanceledException)
            {
                completed.SetResult(new AiScriptRunResult(
                    false,
                    Loc("Ai.RunCancelled", "运行已取消。"),
                    AiErrorCodes.Cancelled));
            }
            catch (Exception exception)
            {
                completed.SetResult(new AiScriptRunResult(
                    false,
                    exception.Message,
                    AiErrorCodes.ToolFailed));
            }
        });
        return completed.Task;
    }

    private static string Summarize(ArcDocument document)
    {
        if (document.Results.Count == 0)
        {
            return $"{document.StatusText}{Loc("Ai.NoOutput", "（无输出）")}";
        }

        var text = new StringBuilder();
        text.Append(document.StatusText).Append(' ').AppendLine(document.ElapsedText);
        foreach (var result in document.Results)
        {
            switch (result)
            {
                case TextResult plain:
                    text.Append('[').Append(plain.Title).AppendLine("]");
                    text.AppendLine(plain.Text);
                    break;
                case GridResult grid:
                    text.Append('[').Append(grid.Title).Append("] ").AppendLine(grid.RowCountText);
                    text.AppendLine(string.Join('\t', grid.Columns.Select(column => column.Header)));
                    foreach (var row in grid.Rows.Take(20))
                    {
                        text.AppendLine(string.Join('\t', row.Cells.Select(cell => cell.Text)));
                    }

                    if (grid.Rows.Count > 20)
                    {
                        text.AppendLine("…");
                    }

                    break;
                case ErrorResult error:
                    text.Append('[').Append(error.Title).Append("] ").AppendLine(error.Message);
                    break;
                case DiagnosticResult diagnostic:
                    text.Append(diagnostic.Title).Append(' ').Append(diagnostic.Location)
                        .Append(' ').AppendLine(diagnostic.Message);
                    break;
                default:
                    text.AppendLine(result.Title);
                    break;
            }
        }

        var summary = text.ToString();
        return summary.Length <= MaxOutputChars
            ? summary
            : summary[..MaxOutputChars] + "\n" + Loc("Ai.Truncated", "…（已截断）");
    }
}

/// <summary>AI 面板里的一条消息；助手流式回复时原地追加文本。</summary>
public sealed class ArcAiMessage : ObservableObject
{
    private string _text;

    public ArcAiMessage(string role, string text, bool isStreaming = false)
    {
        Role = role;
        _text = text;
        IsStreaming = isStreaming;
    }

    /// <summary>取词：键存在用本地化文本，否则回退（与 <see cref="OutputPanelModel"/> 同一套路）。</summary>
    private static string Loc(string key, string fallback) => ArcLocalizationHub.Current?[key] ?? fallback;

    public string Role { get; }

    public bool IsUser => Role == "user";

    public bool IsAssistant => Role == "assistant";

    public bool IsTool => Role == "tool";

    public string Header => IsUser ? Loc("Ai.Sender.User", "你") : IsTool ? Loc("Ai.Sender.Tool", "工具") : Loc("Ai.Sender.Assistant", "助手");

    public string Text
    {
        get => _text;
        set
        {
            if (SetProperty(ref _text, value))
            {
                RaisePropertyChanged(nameof(HasText));
            }
        }
    }

    public bool HasText => !string.IsNullOrEmpty(_text);

    public bool IsStreaming { get; set; }
}

/// <summary>面板中的一个待确认修改；接受时才把全文写回标签。</summary>
public sealed class ArcAiProposal
{
    public ArcAiProposal(AiEditProposal proposal)
    {
        Proposal = proposal;
    }

    /// <summary>取词：键存在用本地化文本，否则回退（与 <see cref="OutputPanelModel"/> 同一套路）。</summary>
    private static string Loc(string key, string fallback) => ArcLocalizationHub.Current?[key] ?? fallback;

    public AiEditProposal Proposal { get; }

    public string Summary => ArcLocalizationHub.Current?.Format("Ai.ProposalSummary", Proposal.DocumentId, Proposal.Hunks.Count)
        ?? $"AI 想修改 {Proposal.DocumentId}（{Proposal.Hunks.Count} 处）";
}

/// <summary>输出面板「AI」页的视图模型：会话、流式回复、取消与内联修改确认。</summary>
public sealed class ArcAiPanelModel : ObservableObject, IDisposable
{
    private readonly ArcDocument _document;
    private readonly IAiAssistant _assistant;
    private readonly IAiSettingsService _settings;
    private readonly IAiEditApplier? _editApplier;
    private readonly Action<Action> _post;
    private readonly List<AiChatMessage> _history = [];
    private readonly ObservableCollection<ArcAiMessage> _messages = [];

    private CancellationTokenSource? _cancellation;
    private string _input = string.Empty;
    private string _statusText = Loc("Ai.Hint", "向 AI 提问，或让它解释结果、修错、生成 SQL。");
    private bool _isBusy;
    private bool _isConfigured;
    private ArcAiProposal? _pendingProposal;

    public ArcAiPanelModel(
        ArcDocument document,
        IAiAssistant assistant,
        IAiSettingsService settings,
        IAiEditApplier? editApplier = null,
        Action<Action>? post = null)
    {
        _document = document ?? throw new ArgumentNullException(nameof(document));
        _assistant = assistant ?? throw new ArgumentNullException(nameof(assistant));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _editApplier = editApplier;
        _post = post ?? (action => action());

        SendCommand = new RelayCommand(SendAsync, () => !IsBusy && !string.IsNullOrWhiteSpace(Input));
        CancelCommand = new RelayCommand(Cancel, () => IsBusy);
        ClearCommand = new RelayCommand(Clear, () => Messages.Count > 0 && !IsBusy);
        ConfigureCommand = new RelayCommand(
            () => ConfigureAsync is null ? Task.CompletedTask : ConfigureAsync(),
            () => !IsBusy);
        AcceptProposalCommand = new RelayCommand(AcceptProposalAsync, () => PendingProposal is not null);
        RejectProposalCommand = new RelayCommand(RejectProposal, () => PendingProposal is not null);

        if (_editApplier is not null)
        {
            _editApplier.ProposalReady += OnProposalReady;
        }

        _settings.Changed += OnSettingsChanged;
        _ = RefreshConfiguredAsync();
    }

    /// <summary>取词：键存在用本地化文本，否则回退（与 <see cref="OutputPanelModel"/> 同一套路）。</summary>
    private static string Loc(string key, string fallback) => ArcLocalizationHub.Current?[key] ?? fallback;

    public ObservableCollection<ArcAiMessage> Messages => _messages;

    public RelayCommand SendCommand { get; }

    public RelayCommand CancelCommand { get; }

    public RelayCommand ClearCommand { get; }

    public RelayCommand ConfigureCommand { get; }

    public RelayCommand AcceptProposalCommand { get; }

    public RelayCommand RejectProposalCommand { get; }

    /// <summary>由壳层接的设置对话框；为空时按钮只提示尚未接入。</summary>
    public Func<Task>? ConfigureAsync { get; set; }

    public string Input
    {
        get => _input;
        set
        {
            if (SetProperty(ref _input, value))
            {
                SendCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public string StatusText
    {
        get => _statusText;
        private set => SetProperty(ref _statusText, value);
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (!SetProperty(ref _isBusy, value))
            {
                return;
            }

            SendCommand.RaiseCanExecuteChanged();
            CancelCommand.RaiseCanExecuteChanged();
            ClearCommand.RaiseCanExecuteChanged();
            ConfigureCommand.RaiseCanExecuteChanged();
        }
    }

    public bool IsConfigured
    {
        get => _isConfigured;
        private set
        {
            if (SetProperty(ref _isConfigured, value))
            {
                RaisePropertyChanged(nameof(ConfigurationText));
            }
        }
    }

    public string ConfigurationText
    {
        get
        {
            var profile = _settings.Current.ActiveProfile;
            if (profile is null)
            {
                return Loc("Ai.NotConfigured", "尚未配置 AI。");
            }

            return IsConfigured
                ? $"{profile.Model} @ {profile.Endpoint}"
                : ArcLocalizationHub.Current?.Format("Ai.KeyMissing", profile.Model, profile.Endpoint)
                    ?? $"缺少密钥：{profile.Model} @ {profile.Endpoint}";
        }
    }

    public ArcAiProposal? PendingProposal
    {
        get => _pendingProposal;
        private set
        {
            if (!SetProperty(ref _pendingProposal, value))
            {
                return;
            }

            RaisePropertyChanged(nameof(HasPendingProposal));
            AcceptProposalCommand.RaiseCanExecuteChanged();
            RejectProposalCommand.RaiseCanExecuteChanged();
        }
    }

    public bool HasPendingProposal => _pendingProposal is not null;

    public bool HasMessages => _messages.Count > 0;

    public async Task SendAsync()
    {
        var text = Input.Trim();
        if (text.Length == 0 || IsBusy)
        {
            return;
        }

        if (!IsConfigured)
        {
            AddMessage("tool", Loc("Ai.ConfigureHint", "尚未配置 AI：点右上角「设置」填写端点、模型与会话密钥（密钥只保存在内存）。"));
            StatusText = Loc("Ai.NeedConfigure", "需要先配置 AI。");
            return;
        }

        Input = string.Empty;
        AddMessage("user", text);
        var reply = AddMessage("assistant", string.Empty, streaming: true);
        IsBusy = true;
        StatusText = Loc("Ai.Replying", "AI 正在回复…");
        _cancellation = new CancellationTokenSource();
        try
        {
            var request = new AiChatRequest(
                text,
                History: _history.ToArray(),
                IncludeSelection: false,
                IncludeLastRun: true);
            await foreach (var item in _assistant.SendAsync(request, _cancellation.Token)
                               .ConfigureAwait(true))
            {
                ApplyEvent(item, reply);
            }

            if (string.IsNullOrWhiteSpace(reply.Text))
            {
                reply.Text = Loc("Ai.NoReplyText", "（AI 没有返回文本）");
            }

            StatusText = Loc("Ai.Done", "回复完成。");
        }
        catch (OperationCanceledException)
        {
            if (string.IsNullOrWhiteSpace(reply.Text))
            {
                reply.Text = Loc("Ai.Cancelled", "已取消。");
            }

            StatusText = Loc("Ai.Cancelled", "已取消。");
        }
        catch (Exception exception)
        {
            reply.Text = ArcLocalizationHub.Current?.Format("Ai.RequestFailed", exception.Message)
                ?? $"请求失败：{exception.Message}";
            StatusText = Loc("Ai.Failed", "请求失败。");
        }
        finally
        {
            reply.IsStreaming = false;
            RaisePropertyChanged(nameof(Messages));
            _cancellation?.Dispose();
            _cancellation = null;
            _history.Add(new AiChatMessage("user", text));
            if (!string.IsNullOrWhiteSpace(reply.Text))
            {
                _history.Add(new AiChatMessage("assistant", reply.Text));
            }

            TrimHistory();
            IsBusy = false;
            RaisePropertyChanged(nameof(HasMessages));
            ClearCommand.RaiseCanExecuteChanged();
        }
    }

    public void Cancel()
    {
        _cancellation?.Cancel();
        StatusText = Loc("Ai.Cancelling", "正在取消…");
    }

    public void Clear()
    {
        if (IsBusy)
        {
            return;
        }

        _messages.Clear();
        _history.Clear();
        PendingProposal = null;
        StatusText = Loc("Ai.Cleared", "已清空对话。");
        RaisePropertyChanged(nameof(HasMessages));
        ClearCommand.RaiseCanExecuteChanged();
    }

    public async Task RefreshConfiguredAsync()
    {
        var profile = _settings.Current.ActiveProfile;
        IsConfigured = profile is not null &&
            await _settings.HasApiKeyAsync(profile.Id, CancellationToken.None).ConfigureAwait(true);
        RaisePropertyChanged(nameof(ConfigurationText));
    }

    public void RequestFocusInput() => RaisePropertyChanged(nameof(Input));

    private void ApplyEvent(AiChatEvent item, ArcAiMessage reply)
    {
        switch (item)
        {
            case AiTextDelta delta:
                reply.Text += delta.Text;
                break;
            case AiReasoningDelta:
                break;
            case AiToolCallEvent call:
                AddMessage("tool", ArcLocalizationHub.Current?.Format("Ai.CallingTool", call.ToolName) ?? $"调用 {call.ToolName} …");
                StatusText = ArcLocalizationHub.Current?.Format("Ai.CallingToolStatus", call.ToolName)
                    ?? $"AI 正在调用 {call.ToolName}…";
                break;
            case AiToolResultEvent result:
                AddMessage(
                    "tool",
                    ArcLocalizationHub.Current?.Format(
                        "Ai.ToolResult",
                        result.ToolName,
                        result.Success ? Loc("Ai.ToolDone", "完成") : Loc("Ai.ToolFailed", "失败"),
                        result.Summary)
                    ?? $"{result.ToolName}：{(result.Success ? "完成" : "失败")} {result.Summary}");
                break;
            case AiCompleted:
                StatusText = Loc("Ai.Done", "回复完成。");
                break;
            case AiFailed failed:
                AddMessage("tool", ArcLocalizationHub.Current?.Format("Ai.ErrorDetail", failed.ErrorCode, failed.Message)
                    ?? $"AI 失败（{failed.ErrorCode}）：{failed.Message}");
                StatusText = Loc("Ai.ReturnedError", "AI 返回错误。");
                break;
        }
    }

    private ArcAiMessage AddMessage(string role, string text, bool streaming = false)
    {
        var message = new ArcAiMessage(role, text, streaming);
        _messages.Add(message);
        RaisePropertyChanged(nameof(HasMessages));
        ClearCommand.RaiseCanExecuteChanged();
        return message;
    }

    private void TrimHistory()
    {
        const int maxMessages = 40;
        if (_history.Count > maxMessages)
        {
            _history.RemoveRange(0, _history.Count - maxMessages);
        }
    }

    private void OnSettingsChanged(object? sender, EventArgs e) => _ = RefreshConfiguredAsync();

    private void OnProposalReady(object? sender, AiEditProposal proposal)
    {
        _post(() =>
        {
            PendingProposal = new ArcAiProposal(proposal);
            StatusText = Loc("Ai.ProposalPending", "AI 准备修改当前脚本，确认后才会写入。");
        });
    }

    private async Task AcceptProposalAsync()
    {
        var pending = PendingProposal;
        if (pending is null || _editApplier is null)
        {
            return;
        }

        var result = await _editApplier.AcceptAsync(pending.Proposal, CancellationToken.None)
            .ConfigureAwait(true);
        StatusText = result.Applied
            ? Loc("Ai.Applied", "已把 AI 的修改写入当前标签。")
            : ArcLocalizationHub.Current?.Format("Ai.ApplyFailed", result.Message ?? string.Empty) ?? $"写入失败：{result.Message}";
        PendingProposal = null;
    }

    private void RejectProposal()
    {
        if (PendingProposal is { } pending)
        {
            _editApplier?.Reject(pending.Proposal);
        }

        PendingProposal = null;
        StatusText = Loc("Ai.Ignored", "已忽略 AI 的修改。");
    }

    public void Dispose()
    {
        _settings.Changed -= OnSettingsChanged;
        if (_editApplier is not null)
        {
            _editApplier.ProposalReady -= OnProposalReady;
        }

        _cancellation?.Cancel();
        _cancellation?.Dispose();
        _cancellation = null;
        GC.SuppressFinalize(this);
    }
}

/// <summary>写操作审批：壳层可挂一个确认对话框；没有挂时按拒绝处理。</summary>
public sealed class ArcApprovalPrompt : IAiApprovalPrompt
{
    public Func<AiApprovalRequest, CancellationToken, Task<AiApprovalDecision>>? Handler { get; set; }

    public Task<AiApprovalDecision> RequestAsync(
        AiApprovalRequest request,
        CancellationToken cancellationToken) =>
        Handler is null
            ? Task.FromResult(AiApprovalDecision.Denied)
            : Handler(request, cancellationToken);
}

/// <summary>壳层拿这一份就能建面板、改设置、测连接；密钥仍只经过 ISecretStore。</summary>
public sealed class ArcAiAssistantService
{
    private readonly Action<Action>? _post;

    public ArcAiAssistantService(
        IAiAssistant assistant,
        IAiSettingsService settings,
        IAiEditApplier editApplier,
        Action<Action>? post = null,
        ArcApprovalPrompt? approval = null)
    {
        Assistant = assistant ?? throw new ArgumentNullException(nameof(assistant));
        Settings = settings ?? throw new ArgumentNullException(nameof(settings));
        EditApplier = editApplier ?? throw new ArgumentNullException(nameof(editApplier));
        _post = post;
        Approval = approval;
    }

    /// <summary>取词：键存在用本地化文本，否则回退（与 <see cref="OutputPanelModel"/> 同一套路）。</summary>
    private static string Loc(string key, string fallback) => ArcLocalizationHub.Current?[key] ?? fallback;

    public IAiAssistant Assistant { get; }

    public IAiSettingsService Settings { get; }

    public IAiEditApplier EditApplier { get; }

    /// <summary>写/运行工具的审批入口；壳层挂上对话框后才会真正放行。</summary>
    public ArcApprovalPrompt? Approval { get; }

    public AiProfile? ActiveProfile => Settings.Current.ActiveProfile;

    public ArcAiPanelModel CreatePanel(ArcDocument document) =>
        new(document, Assistant, Settings, EditApplier, _post);

    public Task SetApiKeyAsync(string apiKey, CancellationToken cancellationToken)
    {
        var profile = ActiveProfile ??
            throw new InvalidOperationException(Loc("Ai.NoEndpoint", "尚未配置 AI 端点与模型。"));
        return Settings.SetApiKeyAsync(profile.Id, apiKey, cancellationToken);
    }

    public Task<AiConnectionTestResult> TestAsync(CancellationToken cancellationToken)
    {
        var profile = ActiveProfile ??
            throw new InvalidOperationException(Loc("Ai.NoEndpoint", "尚未配置 AI 端点与模型。"));
        return Settings.TestAsync(profile.Id, cancellationToken);
    }

    public async Task SaveProfileAsync(
        string endpoint,
        string model,
        CancellationToken cancellationToken)
    {
        var current = Settings.Current;
        var profile = current.ActiveProfile;
        var updated = new AiProfile(
            profile?.Id ?? "arc-default",
            profile?.Name ?? "Arc",
            endpoint.Trim(),
            model.Trim(),
            profile?.KeyReference ?? "ai.api-key",
            profile?.Temperature,
            profile?.MaxOutputTokens ?? 2048,
            profile?.RequestTimeoutSeconds ?? 120);
        await Settings.SaveAsync(new AiSettingsSnapshot(updated.Id, [updated]), cancellationToken)
            .ConfigureAwait(true);
    }
}
