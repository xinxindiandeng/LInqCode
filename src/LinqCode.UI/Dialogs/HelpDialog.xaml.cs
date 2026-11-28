using System.Windows;
using System.Windows.Controls;
using LinqCode.Core.Help;
using LinqCode.Localization;
using LinqCode.UI.Themes;

namespace LinqCode.UI.Dialogs;

/// <summary>
/// 帮助中心：左侧主题列表 + 右上搜索 + 右侧正文。
/// 内容与搜索判定都在 <see cref="HelpCatalog"/>，本类只做绑定与选中状态。
/// </summary>
public partial class HelpDialog : Window
{
    private readonly ILocalizer _localizer;
    private readonly string? _initialTopicId;
    private IReadOnlyList<HelpTopic> _visible = HelpCatalog.Topics;

    public HelpDialog(ILocalizer localizer, string? topicId = null)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        InitializeComponent();
        ThemeManager.ApplyToWindow(this);
        _localizer = localizer;
        _initialTopicId = topicId;
        Refresh();
    }

    /// <summary>按当前搜索词重算列表；优先保留原来的选中主题。</summary>
    private void Refresh()
    {
        var previousId = (_visible.ElementAtOrDefault(TopicList.SelectedIndex))?.Id ?? _initialTopicId;
        _visible = HelpCatalog.Search(SearchBox.Text, key => _localizer[key]);

        if (_visible.Count == 0)
        {
            TopicList.ItemsSource = Array.Empty<string>();
            BodyBox.Text = _localizer["Dialog.Help.NoResults"];
            return;
        }

        TopicList.ItemsSource = _visible.Select(topic => _localizer[topic.TitleKey]).ToArray();
        var index = Math.Max(0, IndexOf(previousId));
        TopicList.SelectedIndex = index;
    }

    private int IndexOf(string? id)
    {
        if (string.IsNullOrEmpty(id))
        {
            return 0;
        }

        for (var i = 0; i < _visible.Count; i++)
        {
            if (_visible[i].Id == id)
            {
                return i;
            }
        }

        return 0;
    }

    private void OnSearchChanged(object sender, TextChangedEventArgs e)
    {
        if (IsLoaded || BodyBox is not null)
        {
            Refresh();
        }
    }

    private void OnTopicChanged(object sender, SelectionChangedEventArgs e)
    {
        var index = TopicList.SelectedIndex;
        if (index >= 0 && index < _visible.Count)
        {
            BodyBox.Text = HelpCatalog.ResolveBody(_visible[index], key => _localizer[key]);
            BodyBox.ScrollToHome();
        }
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();
}
