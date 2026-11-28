using LinqCode.Abstractions.Collections;
using LinqCode.Abstractions.Plugins;
using LinqCode.Arc.Localization;
using LinqCode.Arc.Services.Mvvm;

namespace LinqCode.Arc.Services.Plugins;

/// <summary>菜单里的一条插件命令：已经去掉本地化键与参数，只剩可显示的东西。</summary>
/// <param name="Id">命令 ID，执行时原样回传给宿主。</param>
/// <param name="Text">显示文本：清单里的字面名称优先，没有才退回本地化键。</param>
/// <param name="IsAvailable">插件处于禁用/故障态时为 false，菜单项置灰但仍显示。</param>
public sealed record ArcPluginCommand(string Id, string Text, bool IsAvailable)
{
    /// <summary>菜单项的可执行状态。命令对象本身不拦，界面据此置灰。</summary>
    public bool CanRun => IsAvailable;
}

/// <summary>
/// 插件层门面：把 <see cref="IPluginManager"/> 包成界面能直接绑定的形状。
/// </summary>
/// <remarks>
/// 界面不直接拿 <see cref="IPluginManager"/>，原因有两条：
/// 一是它的 <see cref="IPluginManager.Changed"/> 在后台线程触发，界面拿到会踩跨线程改集合；
/// 二是它的类型面向宿主（权限、状态机、加载报告），菜单只需要「一行文字 + 一个 ID」。
/// 这一层做减法，同时把线程切换收在一个地方。
/// </remarks>
public sealed class ArcPluginService : ObservableObject
{
    private readonly IPluginManager _manager;
    private readonly Action<Action> _post;
    private bool _loading;
    private string _statusText = Loc("Plugin.NotLoaded", "插件未加载");

    public ArcPluginService(IPluginManager manager, Action<Action>? post = null)
    {
        ArgumentNullException.ThrowIfNull(manager);
        _manager = manager;
        _post = post ?? (action => action());

        // 宿主会在启用/禁用/卸载后 RaiseChanged：命令表变了，菜单要跟着变。
        _manager.Changed += (_, _) => _post(SyncCommands);
    }

    /// <summary>取词：键存在用本地化文本，否则回退（与 <see cref="OutputPanelModel"/> 同一套路）。</summary>
    private static string Loc(string key, string fallback) => ArcLocalizationHub.Current?[key] ?? fallback;

    /// <summary>菜单项来源。与宿主的命令表保持同序。</summary>
    public BulkObservableCollection<ArcPluginCommand> Commands { get; } = new();

    public bool HasCommands => Commands.Count > 0;

    public string StatusText
    {
        get => _statusText;
        private set => SetProperty(ref _statusText, value);
    }

    public bool IsLoading
    {
        get => _loading;
        private set => SetProperty(ref _loading, value);
    }

    /// <summary>已发现的插件数（含被拒绝/故障的）。</summary>
    public int PluginCount => _manager.Plugins.Count;

    /// <summary>扫描插件根并加载。失败不抛：插件坏了不该让整个前端起不来。</summary>
    /// <returns>加载成功的插件数。</returns>
    public async Task<int> LoadAsync(CancellationToken cancellationToken)
    {
        if (IsLoading)
        {
            return 0;
        }

        IsLoading = true;
        StatusText = Loc("Plugin.Loading", "正在加载插件…");
        try
        {
            var report = await _manager.LoadAllAsync(cancellationToken).ConfigureAwait(true);
            SyncCommands();

            var loaded = report.Results.Count(result => result.Success);
            StatusText = PluginCount == 0
                ? Loc("Plugin.None", "未发现插件")
                : ArcLocalizationHub.Current?.Format("Plugin.Loaded", PluginCount, Commands.Count, loaded)
                    ?? $"插件 {PluginCount} 个，命令 {Commands.Count} 条（本次加载 {loaded} 个）";
            return loaded;
        }
        catch (OperationCanceledException)
        {
            StatusText = Loc("Plugin.LoadCancelled", "插件加载已取消");
            return 0;
        }
        catch (Exception ex)
        {
            // 插件目录里可能躺着一个坏清单：说清楚，但不动主流程。
            StatusText = ArcLocalizationHub.Current?.Format("Plugin.LoadFailed", ex.Message)
                ?? $"插件加载失败：{ex.Message}";
            return 0;
        }
        finally
        {
            IsLoading = false;
        }
    }

    /// <summary>
    /// 执行一条插件命令，并把插件写回的脚本文本落到目标文档上。
    /// </summary>
    /// <param name="commandId">命令 ID。</param>
    /// <param name="document">要作用的文档；为空时插件只收到只读快照。</param>
    public async Task ExecuteAsync(
        string commandId,
        Documents.ArcDocument? document,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(commandId);

        // 插件拿到的是快照 + 一个替换入口：它不能直接抓界面对象，换文本的动作由宿主执行。
        var invocation = new PluginCommandInvocation(
            CurrentFilePath: null,
            CurrentScriptText: document?.Code,
            ReplaceScriptTextAsync: (text, _) =>
            {
                if (document is not null && text is not null)
                {
                    document.Code = text;
                }

                return Task.CompletedTask;
            });

        await _manager.ExecuteCommandAsync(commandId, invocation, cancellationToken).ConfigureAwait(true);
    }

    /// <summary>按宿主的命令表重建菜单项。宿主已经排好序，这里不重排。</summary>
    public void SyncCommands()
    {
        var items = new List<ArcPluginCommand>(_manager.Commands.Count);
        foreach (var descriptor in _manager.Commands)
        {
            var text = string.IsNullOrWhiteSpace(descriptor.DisplayName)
                ? descriptor.TextKey
                : descriptor.DisplayName;
            items.Add(new ArcPluginCommand(descriptor.Id, text, descriptor.IsAvailable));
        }

        Commands.ReplaceAll(items);
        RaisePropertyChanged(nameof(HasCommands));
        RaisePropertyChanged(nameof(PluginCount));
    }
}
