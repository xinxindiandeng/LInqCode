using System.Windows;
using System.Windows.Input;
using ICSharpCode.AvalonEdit.Highlighting;
using LinqCode.Abstractions.Semantic;
using LinqCode.UI.Editor;
using LinqCode.UI.Localization;
using LinqCode.UI.Themes;

namespace LinqCode.UI.Dialogs;

public partial class DeclarationDialog : Window
{
    // 跳转：点锚点 → 取消上一次导航 → 取新声明 → 入栈。取消令牌必须每次换新，否则第二次跳转立刻被取消。
    private void OnBackClick(object sender, RoutedEventArgs e) => GoBack();

    // ---- 导航 ----

    private void GoBack()
    {
        if (_history.Count == 0)
        {
            return;
        }

        var previous = _history[^1];
        _history.RemoveAt(_history.Count - 1);
        Render(previous);
    }

    private async Task NavigateAsync(DeclarationAnchor anchor)
    {
        if (_describe is null || _navigating)
        {
            return;
        }

        _navigating = true;
        var previousCursor = Cursor;
        Cursor = Cursors.Wait;
        try
        {
            _navigateCts?.Cancel();
            _navigateCts?.Dispose();
            var cts = new CancellationTokenSource();
            _navigateCts = cts;

            var next = await _describe(anchor.Key, cts.Token);
            if (cts.IsCancellationRequested)
            {
                return;
            }

            if (next.IsEmpty)
            {
                // 解析不到就留在原地，但要说一句话：静默无反应会让人以为窗口卡了。
                MetaText.Text = LocalizationHub.Current?.Format(
                    "Declaration.Meta.Unresolved",
                    DescribeMeta(_current),
                    anchor.Title)
                    ?? $"{DescribeMeta(_current)}  ·  Could not resolve {anchor.Title}";
                return;
            }

            _history.Add(_current);
            Render(next);
        }
        catch (OperationCanceledException)
        {
            // 连点两次时前一次作废，什么都不用做。
        }
        catch (Exception)
        {
            MetaText.Text = LocalizationHub.Current?.Format(
                "Declaration.Meta.ResolveFailed",
                DescribeMeta(_current),
                anchor.Title)
                ?? $"{DescribeMeta(_current)}  ·  Failed to resolve {anchor.Title}";
        }
        finally
        {
            Cursor = previousCursor;
            _navigating = false;
        }
    }
}
