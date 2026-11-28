using Avalonia.Controls;
using Avalonia.Interactivity;
using LinqCode.Arc.Localization;
using LinqCode.Core.Help;

namespace LinqCode.Arc.Dialogs;

/// <summary>
/// 帮助中心：主题列表 + 搜索 + 正文。判定（搜索/正文拼接）全在内核 <see cref="HelpCatalog"/>，
/// 本类只负责把本地化后的标题与正文放进控件。
/// </summary>
public partial class HelpDialog : Window
{
    private readonly string? _initialTopicId;
    private IReadOnlyList<HelpTopic> _visible = HelpCatalog.Topics;

    public HelpDialog()
        : this(null)
    {
    }

    public HelpDialog(string? topicId)
    {
        InitializeComponent();
        _initialTopicId = topicId;
        Refresh();
    }

    private static string? Translate(string key) => ArcLocalizationHub.Current?[key];

    private void Refresh()
    {
        var previousId = SelectedTopic()?.Id ?? _initialTopicId;
        _visible = HelpCatalog.Search(SearchBox.Text, Translate);

        if (_visible.Count == 0)
        {
            TopicList.ItemsSource = Array.Empty<HelpEntry>();
            BodyBox.Text = Translate("Dialog.Help.NoResults") ?? "No matching help topics.";
            return;
        }

        TopicList.ItemsSource = _visible
            .Select(topic => new HelpEntry(topic.Id, Translate(topic.TitleKey) ?? topic.TitleKey))
            .ToArray();
        TopicList.SelectedIndex = Math.Max(0, IndexOf(previousId));
    }

    private HelpTopic? SelectedTopic()
    {
        var index = TopicList.SelectedIndex;
        return index >= 0 && index < _visible.Count ? _visible[index] : null;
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

    private void OnSearchChanged(object? sender, TextChangedEventArgs e)
    {
        if (BodyBox is not null)
        {
            Refresh();
        }
    }

    private void OnTopicChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (SelectedTopic() is { } topic && BodyBox is not null)
        {
            BodyBox.Text = HelpCatalog.ResolveBody(topic, Translate);
            BodyBox.CaretIndex = 0;
        }
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e) => Close();
}

/// <summary>列表项：标题已本地化，Id 用于搜索后保持选中。</summary>
public sealed record HelpEntry(string Id, string Title);
