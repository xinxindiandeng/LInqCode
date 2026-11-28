using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using LinqCode.Core.Text;
using LinqCode.UI.Localization;

namespace LinqCode.UI.Editor;

/// <summary>
/// 编辑器顶部的查找/替换条。只做"显示与收集输入"，命中判定交给 <see cref="TextSearch"/>，
/// 选区与高亮由 <see cref="CodeEditor"/> 负责——这样引擎能被两个前端共用，也能单独测。
/// </summary>
public partial class FindReplaceBar : UserControl
{
    public FindReplaceBar()
    {
        InitializeComponent();
    }

    /// <summary>查找词或任一选项发生变化：调用方据此重新统计并刷新高亮。</summary>
    public event EventHandler? QueryChanged;

    public event EventHandler? NextRequested;

    public event EventHandler? PreviousRequested;

    public event EventHandler? ReplaceRequested;

    public event EventHandler? ReplaceAllRequested;

    public event EventHandler? CloseRequested;

    public string Query => QueryBox.Text;

    public string Replacement => ReplaceBox.Text;

    /// <summary>当前勾选的三项，直接换算成引擎选项。</summary>
    public TextSearchOptions Options => new(
        MatchCase: MatchCaseToggle.IsChecked == true,
        WholeWord: WholeWordToggle.IsChecked == true,
        UseRegex: RegexToggle.IsChecked == true);

    public bool IsReplaceMode => ReplacePanel.Visibility == Visibility.Visible;

    /// <summary>
    /// 打开查找条。<paramref name="seedFromSelection"/> 为真且编辑器有单行选中内容时，
    /// 用它预填查找框（Ctrl+H 选中一个词直接替换，是最高频的用法）。
    /// </summary>
    public void Open(bool replaceMode, string? seed = null, bool seedFromSelection = false)
    {
        SetReplaceMode(replaceMode);
        if (!string.IsNullOrEmpty(seed) && (seedFromSelection || string.IsNullOrEmpty(QueryBox.Text)))
        {
            QueryBox.Text = seed;
        }

        Visibility = Visibility.Visible;
        FocusQuery();
        // 手动全选，免去用户进条后还要按 Ctrl+A。
        QueryBox.SelectAll();
        ShowStatus(null);
    }

    public void Close()
    {
        Visibility = Visibility.Collapsed;
        ShowStatus(null);
    }

    public void SetReplaceMode(bool replaceMode)
    {
        ReplacePanel.Visibility = replaceMode ? Visibility.Visible : Visibility.Collapsed;
        ReplaceButton.Visibility = replaceMode ? Visibility.Visible : Visibility.Collapsed;
        ReplaceAllButton.Visibility = replaceMode ? Visibility.Visible : Visibility.Collapsed;
    }

    public void FocusQuery()
    {
        QueryBox.Focus();
        Keyboard.Focus(QueryBox);
    }

    public void FocusReplace()
    {
        ReplaceBox.Focus();
        Keyboard.Focus(ReplaceBox);
    }

    /// <summary>状态文字（"第 3 / 共 12 处"、"已替换 5 处"）；null 清空。</summary>
    public void ShowStatus(string? text, bool error = false)
    {
        StatusText.Text = text ?? string.Empty;
        // 用 TryFindResource：主题资源还没加载时（离屏测试、启动早期）不能因此抛异常。
        StatusText.Foreground = (error
            ? TryFindResource("ErrorBrush")
            : TryFindResource("MutedForegroundBrush")) as System.Windows.Media.Brush
            ?? System.Windows.Media.Brushes.Gray;
    }

    /// <summary>"第 N / 共 M 处"：N 为 0 时说明光标不在任何匹配上。</summary>
    public void ShowMatchStatus(int index, int total)
    {
        if (total <= 0)
        {
            ShowStatus(LocalizationHub.Current?["Find.NoMatches"] ?? "No matches found", error: true);
            return;
        }

        ShowStatus(LocalizationHub.Current?.Format("Find.MatchCount", Math.Clamp(index, 1, total), total)
            ?? $"{index} / {total}");
    }

    private void OnQueryTextChanged(object sender, TextChangedEventArgs e) => Raise(QueryChanged);

    private void OnReplaceTextChanged(object sender, TextChangedEventArgs e) => Raise(QueryChanged);

    private void OnOptionChanged(object sender, RoutedEventArgs e) => Raise(QueryChanged);

    private void OnNextClick(object sender, RoutedEventArgs e) => Raise(NextRequested);

    private void OnPreviousClick(object sender, RoutedEventArgs e) => Raise(PreviousRequested);

    private void OnReplaceClick(object sender, RoutedEventArgs e) => Raise(ReplaceRequested);

    private void OnReplaceAllClick(object sender, RoutedEventArgs e) => Raise(ReplaceAllRequested);

    private void OnCloseClick(object sender, RoutedEventArgs e) => Raise(CloseRequested);

    private void OnQueryKeyDown(object sender, KeyEventArgs e) => HandleKey(e, fromReplaceBox: false);

    private void OnReplaceKeyDown(object sender, KeyEventArgs e) => HandleKey(e, fromReplaceBox: true);

    /// <summary>
    /// 键盘约定与 LINQPad 一致：Enter 下一处、Shift+Enter 上一处、Esc 关闭；
    /// 在替换框里回车表示"换掉这一处再跳到下一处"。
    /// </summary>
    private void HandleKey(KeyEventArgs e, bool fromReplaceBox)
    {
        switch (e.Key)
        {
            case Key.Enter when fromReplaceBox:
                e.Handled = true;
                Raise(ReplaceRequested);
                break;
            case Key.Enter:
                e.Handled = true;
                Raise(e.KeyboardDevice.Modifiers.HasFlag(ModifierKeys.Shift) ? PreviousRequested : NextRequested);
                break;
            case Key.Escape:
                e.Handled = true;
                Raise(CloseRequested);
                break;
        }
    }

    private static void Raise(EventHandler? handler) => handler?.Invoke(null, EventArgs.Empty);
}
