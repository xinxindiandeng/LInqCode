using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Windows.Threading;

namespace LinqCode.UI.Shell;

/// <summary>热重载需要的主视图能力。</summary>
internal interface IHotReloadHost
{
    ObservableCollection<QueryTabViewModel> Tabs { get; }

    QueryTabViewModel? SelectedTab { get; }

    bool HotReload { get; }

    bool IsRunning { get; }

    void NotifyWorkspaceChanged();

    void RequestRun();
}

/// <summary>编辑停顿后自动重跑：定时器与标签页订阅集中在这里，ViewModel 只转发状态。</summary>
internal sealed class HotReloadCoordinator : IDisposable
{
    private readonly IHotReloadHost _host;
    private readonly DispatcherTimer _timer;

    public HotReloadCoordinator(IHotReloadHost host)
    {
        _host = host;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) };
        _timer.Tick += OnTick;
        _host.Tabs.CollectionChanged += OnTabsChanged;
    }

    public void Dispose()
    {
        _timer.Stop();
        _timer.Tick -= OnTick;
        _host.Tabs.CollectionChanged -= OnTabsChanged;
    }

    private void OnTabsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.OldItems is not null)
        {
            foreach (QueryTabViewModel tab in e.OldItems)
            {
                tab.CodeEdited -= OnCodeEdited;
            }
        }

        if (e.NewItems is not null)
        {
            foreach (QueryTabViewModel tab in e.NewItems)
            {
                tab.CodeEdited += OnCodeEdited;
            }
        }
    }

    private void OnCodeEdited(object? sender, EventArgs e)
    {
        _host.NotifyWorkspaceChanged();
        if (!_host.HotReload
            || _host.IsRunning
            || !ReferenceEquals(sender, _host.SelectedTab)
            || sender is not QueryTabViewModel { HasRun: true })
        {
            return;
        }

        _timer.Stop();
        _timer.Start();
    }

    private void OnTick(object? sender, EventArgs e)
    {
        _timer.Stop();
        if (!_host.HotReload || _host.IsRunning || _host.SelectedTab is not { HasRun: true })
        {
            return;
        }

        _host.RequestRun();
    }
}
