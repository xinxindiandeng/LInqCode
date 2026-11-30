using System.Collections;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using LinqCode.Abstractions.Connections;
using LinqCode.Abstractions.Schema;
using LinqCode.UI.Localization;

namespace LinqCode.UI.Schema;

public partial class SchemaTreeView : UserControl
{
    // 加载：依赖属性变化与集合变化都触发重载，_loadVersion 用来丢弃过期结果。
    private static void OnConnectionsChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var view = (SchemaTreeView)d;
        if (e.OldValue is INotifyCollectionChanged oldCollection)
        {
            oldCollection.CollectionChanged -= view.OnConnectionsCollectionChanged;
        }

        if (e.NewValue is INotifyCollectionChanged newCollection)
        {
            newCollection.CollectionChanged += view.OnConnectionsCollectionChanged;
        }

        view.UpdateEmptyState();
        _ = view.ReloadAsync();
    }

    private static void OnSelectedConnectionChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        ((SchemaTreeView)d).OnSelectedConnectionChanged();

    private static void OnLoaderChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        _ = ((SchemaTreeView)d).ReloadAsync();

    private void OnConnectionsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e) =>
        _ = ReloadAsync();

    private void OnSelectedConnectionChanged()
    {
        var connection = SelectedConnection;
        if (connection is null)
        {
            return;
        }

        var match = _loadedRoots.FirstOrDefault(root => root.Connection.Id == connection.Id);
        if (match is not null && !match.IsExpanded)
        {
            match.IsExpanded = true;
        }
    }

    private async Task ReloadAsync()
    {
        var version = ++_loadVersion;
        _roots.Clear();
        _loadedRoots.Clear();
        _loaded = false;
        UpdateEmptyState();

        var loader = Loader;
        var connections = Connections?.Cast<IConnectionInfo>().ToList() ?? [];
        if (loader is null || connections.Count == 0)
        {
            return;
        }

        try
        {
            var localizer = LocalizationHub.Current!;
            foreach (var connection in connections)
            {
                _loadedRoots.Add(SchemaTreeItem.CreateConnectionNode(loader, connection, localizer));
            }

            if (version != _loadVersion)
            {
                return;
            }

            _loaded = true;
            var selected = SelectedConnection ?? connections[0];
            var root = _loadedRoots.FirstOrDefault(item => item.Connection.Id == selected.Id)
                ?? _loadedRoots[0];
            root.IsExpanded = true;
            ApplyFilter();
        }
        catch (Exception ex)
        {
            if (version != _loadVersion)
            {
                return;
            }

            EmptyText.Text = LocalizationHub.Current?.Format("Schema.Error", ex.Message) ?? ex.Message;
            EmptyHint.Visibility = Visibility.Collapsed;
            EmptyState.Visibility = Visibility.Visible;
        }
    }
}
