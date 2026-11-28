using System.Collections.ObjectModel;
using System.Windows;
using LinqCode.Abstractions.Modules;
using LinqCode.Abstractions.Plugins;
using LinqCode.Diagnostics.ErrorReporting;
using LinqCode.Localization;
using LinqCode.UI.Commands;
using LinqCode.UI.Dialogs;
using LinqCode.UI.Mvvm;

namespace LinqCode.UI.Shell;

/// <summary>插件状态刷新与插件命令执行需要的主视图能力。</summary>
internal interface IPluginHost
{
    QueryTabViewModel? SelectedTab { get; }

    string StatusText { get; set; }

    ObservableCollection<PluginCommandMenuItem> PluginCommands { get; }

    void RaisePluginCommandsChanged();

    void RefreshConnectionDrivers(IEnumerable<ConnectionDriverOption> drivers);
}

/// <summary>
/// 插件协调器用到的端口。命令与驱动优先来自贡献表（<paramref name="Contributions"/>），
/// 宿主没接贡献表时才退回 <see cref="IPluginManager"/>，以保证无容器场景仍可用。
/// </summary>
internal sealed record PluginServices(
    IPluginManager? Manager,
    IContributionRegistry? Contributions,
    ILocalizer Localizer,
    IErrorReporter Reporter);

/// <summary>插件管理器：变更事件转发、菜单命令刷新、插件命令执行。</summary>
internal sealed class PluginCoordinator : IDisposable
{
    private readonly IPluginHost _host;
    private readonly PluginServices _services;

    public PluginCoordinator(IPluginHost host, PluginServices services)
    {
        _host = host;
        _services = services;
        if (_services.Manager is { } manager)
        {
            manager.Changed += OnManagerChanged;
        }

        Refresh();
    }

    public bool IsAvailable => _services.Manager is not null;

    public void ShowManagerDialog()
    {
        if (_services.Manager is not { } manager)
        {
            return;
        }

        new PluginManagerDialog(manager) { Owner = Application.Current?.MainWindow }.ShowDialog();
        Refresh();
    }

    /// <summary>重新读取插件清单：刷新“插件”菜单命令与连接驱动列表。</summary>
    public void Refresh()
    {
        RefreshCommands();
        _host.RefreshConnectionDrivers(ConnectionDrivers());
    }

    private IEnumerable<ConnectionDriverOption> ConnectionDrivers()
    {
        if (_services.Contributions is { } contributions)
        {
            return contributions
                .ForPoint(ContributionPoints.Driver)
                .Select(item => item.Value)
                .OfType<PluginDriverRegistration>()
                .OrderBy(driver => driver.Id, StringComparer.OrdinalIgnoreCase)
                .Select(driver => new ConnectionDriverOption(driver.Id, driver.Name))
                .ToArray();
        }

        return _services.Manager?.Drivers.Select(driver => new ConnectionDriverOption(driver.Id, driver.Name)) ?? [];
    }

    public void Dispose()
    {
        if (_services.Manager is { } manager)
        {
            manager.Changed -= OnManagerChanged;
        }
    }

    private void RefreshCommands()
    {
        _host.PluginCommands.Clear();
        foreach (var entry in CommandEntries())
        {
            _host.PluginCommands.Add(new PluginCommandMenuItem(
                entry.Display,
                new AsyncRelayCommand(
                    () => ExecuteCommandAsync(entry.CommandId),
                    () => entry.IsAvailable)));
        }

        _host.RaisePluginCommandsChanged();
    }

    /// <summary>贡献表是主来源；未接贡献表（无容器/旧宿主）才退回 IPluginManager.Commands。</summary>
    private IReadOnlyList<PluginCommandEntry> CommandEntries()
    {
        if (_services.Contributions is { } contributions)
        {
            return PluginCommandMenu.Build(
                contributions.ForPoint(ContributionPoints.Command),
                _services.Localizer);
        }

        return _services.Manager is { } manager
            ? manager.Commands
                .OrderBy(descriptor => descriptor.Id, StringComparer.Ordinal)
                .Select(descriptor => new PluginCommandEntry(
                    descriptor.Id,
                    PluginCommandMenu.ResolveDisplay(descriptor, _services.Localizer),
                    descriptor.IsAvailable))
                .ToArray()
            : [];
    }

    private async Task ExecuteCommandAsync(string commandId)
    {
        if (_services.Manager is not { } manager || _host.SelectedTab is not { } tab)
        {
            return;
        }

        var invocation = new PluginCommandInvocation(
            tab.FilePath,
            tab.Code,
            (text, _) =>
            {
                tab.Code = text;
                tab.MarkDirty();
                return Task.CompletedTask;
            });

        try
        {
            await manager.ExecuteCommandAsync(commandId, invocation, CancellationToken.None);
            _host.StatusText = _services.Localizer["Status.Ready"];
        }
        catch (Exception ex)
        {
            var reportId = ex.Data["ReportId"] as string;
            if (string.IsNullOrEmpty(reportId))
            {
                reportId = _services.Reporter.Report(ex, new ErrorContext
                {
                    Source = ErrorSource.Plugin,
                    ComponentId = "PluginCommand",
                    Operation = commandId,
                });
            }

            MessageBox.Show(
                $"{ex.Message}\n\nReport: {reportId}",
                _services.Localizer["App.Title"],
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    /// <summary>插件变更可能来自后台线程，切回 UI 线程再刷新。</summary>
    private void OnManagerChanged(object? sender, EventArgs e)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess())
        {
            Refresh();
            return;
        }

        _ = dispatcher.InvokeAsync(Refresh);
    }
}
