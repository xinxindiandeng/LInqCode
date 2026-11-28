using System.Windows;
using System.Windows.Threading;
using LinqCode.Abstractions.Execution;
using LinqCode.Core.Queries;
using LinqCode.Diagnostics.ErrorReporting;
using LinqCode.Localization;

namespace LinqCode.UI.Shell;

/// <summary>恢复协调器需要的主视图能力：标签页集合、确认与增删。</summary>
internal interface IRecoveryHost
{
    IReadOnlyList<QueryTabViewModel> Tabs { get; }

    Func<string, string, bool>? ConfirmRecovery { get; }

    QueryTabViewModel? FindReusableBlankTab();

    void RemoveTab(QueryTabViewModel tab);

    QueryTabViewModel AddRecoveredTab(QueryDocument document, string? path);
}

/// <summary>未保存查询的快照保存与启动恢复（AC-RT-QF-01）。</summary>
internal sealed class RecoveryCoordinator
{
    private readonly IRecoveryService? _service;
    private readonly ILocalizer _localizer;
    private readonly IErrorReporter _reporter;
    private readonly IRecoveryHost _host;
    private readonly DispatcherTimer? _timer;

    public RecoveryCoordinator(
        IRecoveryService? service,
        ILocalizer localizer,
        IErrorReporter reporter,
        IRecoveryHost host,
        int intervalSeconds = 30)
    {
        _service = service;
        _localizer = localizer;
        _reporter = reporter;
        _host = host;

        if (_service is not null)
        {
            // 快照间隔来自设置项 files.autoSaveSeconds；0 或负数会让定时器立即空转，夹一下。
            _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(Math.Clamp(intervalSeconds, 5, 3600)) };
            _timer.Tick += OnTimerTick;
            _timer.Start();
        }
    }

    /// <summary>退出或释放时停止周期快照，避免定时器持有已关闭的标签页。</summary>
    public void StopTimer()
    {
        if (_timer is not null)
        {
            _timer.Stop();
            _timer.Tick -= OnTimerTick;
        }
    }

    private void OnTimerTick(object? sender, EventArgs e) => _ = SaveAsync();

    public async Task SaveAsync()
    {
        var service = _service;
        if (service is null)
        {
            return;
        }

        var now = DateTimeOffset.Now;
        var entries = _host.Tabs
            .Select(tab => (tab.QueryId, Snapshot: tab.IsDirty
                ? RecoverySnapshot.FromDocument(tab.QueryId, tab.FilePath, tab.Document, isDirty: true, now)
                : null))
            .ToArray();

        foreach (var (queryId, snapshot) in entries)
        {
            try
            {
                if (snapshot is null)
                {
                    await service.DeleteAsync(queryId, CancellationToken.None).ConfigureAwait(false);
                }
                else
                {
                    await service.SaveAsync(snapshot, CancellationToken.None).ConfigureAwait(false);
                }
            }
            catch (Exception ex)
            {
                _reporter.Report(ex, "RecoverySave");
            }
        }
    }

    public async Task RestoreAsync()
    {
        var service = _service;
        if (service is null)
        {
            return;
        }

        IReadOnlyList<RecoverySnapshot> snapshots;
        try
        {
            service.CleanupExpired(DateTimeOffset.Now, TimeSpan.FromDays(7));
            snapshots = await service.TryRecoverAsync(CancellationToken.None).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            _reporter.Report(ex, "RecoveryScan");
            return;
        }

        var blankTab = _host.FindReusableBlankTab();

        foreach (var snapshot in snapshots)
        {
            var prompt = _localizer.Format("Recovery.Prompt", snapshot.Path ?? _localizer["App.Untitled"]);
            var title = _localizer["Recovery.Title"];
            var accepted = _host.ConfirmRecovery?.Invoke(prompt, title)
                ?? MessageBox.Show(prompt, title, MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;

            if (!accepted)
            {
                await service.DismissAsync(snapshot.QueryId, CancellationToken.None).ConfigureAwait(true);
                continue;
            }

            if (blankTab is not null)
            {
                _host.RemoveTab(blankTab);
                blankTab = null;
            }

            var tab = _host.AddRecoveredTab(ParseRecoveredDocument(snapshot), snapshot.Path);
            tab.MarkDirty();
            tab.StatusText = _localizer["Recovery.Restored"];

            try
            {
                await service.DeleteAsync(snapshot.QueryId, CancellationToken.None).ConfigureAwait(true);
            }
            catch (Exception ex)
            {
                _reporter.Report(ex, "RecoveryDelete");
            }
        }
    }

    private static QueryDocument ParseRecoveredDocument(RecoverySnapshot snapshot)
    {
        if (string.IsNullOrWhiteSpace(snapshot.HeaderXml))
        {
            return new QueryDocument(new QueryHeader(), snapshot.Text, hadHeader: false);
        }

        try
        {
            return QueryDocument.Parse(snapshot.HeaderXml + Environment.NewLine + snapshot.Text);
        }
        catch (QueryParseException)
        {
            return new QueryDocument(new QueryHeader(), snapshot.Text, hadHeader: false);
        }
    }
}
