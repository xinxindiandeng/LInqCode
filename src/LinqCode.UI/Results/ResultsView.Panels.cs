using System.Collections;
using System.ComponentModel;
using System.Diagnostics;
using System.Net;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using LinqCode.Abstractions.Results;
using LinqCode.UI.Debugging;
using LinqCode.UI.Shell;
using LinqCode.UI.Themes;
using Microsoft.Web.WebView2.Core;
using System.Text.Json;

namespace LinqCode.UI.Results;

public partial class ResultsView
{
    private async Task EnsureSyntaxThenRefreshAsync()
    {
        var tab = _viewModel;
        if (tab is null)
        {
            return;
        }

        await tab.EnsureSyntaxAsync().ConfigureAwait(true);
        RefreshAuxiliaryTexts();
    }

    private void RefreshAuxiliaryTexts()
    {
        _expressionText = _viewModel?.ExpressionTreeText ?? string.Empty;
        if (_expressionView is not null)
        {
            _expressionView.Text = _expressionText;
        }

        ExpressionEmpty.Visibility = string.IsNullOrWhiteSpace(_expressionText)
            ? Visibility.Visible
            : Visibility.Collapsed;

        _sqlText = _viewModel?.SqlText ?? string.Empty;
        if (_sqlView is not null)
        {
            _sqlView.Text = _sqlText;
        }

        SqlEmpty.Visibility = string.IsNullOrWhiteSpace(_sqlText)
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private async void MaybeLoadInspection()
    {
        if (_activeTab != "inspection" || _viewModel is null)
        {
            return;
        }

        _inspectionCts ??= new CancellationTokenSource();
        var token = _inspectionCts.Token;
        try
        {
            await _viewModel.EnsureInspectionAsync(token).ConfigureAwait(true);
            await _viewModel.EnsureNativeInspectionAsync(token).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            // 视图已卸载
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"IL 检查失败：{ex}");
        }
    }

    private void OnPaneToggleChanged(object sender, RoutedEventArgs e)
    {
        if (IsLoaded)
        {
            ApplyPaneToggles();
        }
    }

    private void ApplyPaneToggles() =>
        _inspectionPanel?.SetPanes(ShowCSharpCheck.IsChecked == true, ShowNativeCheck.IsChecked == true);

    private void OnCollapseClick(object sender, RoutedEventArgs e)
    {
        _collapsed = !_collapsed;
        Body.Visibility = _collapsed ? Visibility.Collapsed : Visibility.Visible;
        if (!_collapsed && _activeTab == "results")
        {
            // 折叠期间可能攒了未渲染的结果，展开时补一次。
            Rebuild();
        }
    }

}
