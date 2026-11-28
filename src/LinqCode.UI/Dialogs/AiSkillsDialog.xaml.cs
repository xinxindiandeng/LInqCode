using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using LinqCode.Abstractions.Collections;
using LinqCode.Abstractions.Ai;
using LinqCode.UI.Localization;
using LinqCode.UI.Themes;

namespace LinqCode.UI.Dialogs;

/// <summary>技能包只包含提示词；这里只负责启停，不执行任何脚本。</summary>
public partial class AiSkillsDialog : Window
{
    private readonly IAiSkillCatalog _skills;
    private readonly BulkObservableCollection<SkillRow> _rows = [];
    private readonly CompositeFormat _loadedFormat;
    private readonly CompositeFormat _enabledFormat;
    private readonly CompositeFormat _disabledFormat;

    public AiSkillsDialog(IAiSkillCatalog skills)
    {
        ArgumentNullException.ThrowIfNull(skills);
        InitializeComponent();
        ThemeManager.ApplyToWindow(this);
        _skills = skills;
        _loadedFormat = CompositeFormat.Parse(L("Dialog.AI.SkillsLoaded", "{0} skills · folder: {1}"));
        _enabledFormat = CompositeFormat.Parse(L("Dialog.AI.SkillEnabled", "Enabled: {0}"));
        _disabledFormat = CompositeFormat.Parse(L("Dialog.AI.SkillDisabled", "Disabled: {0}"));
        SkillList.ItemsSource = _rows;
        Loaded += async (_, _) => await LoadAsync().ConfigureAwait(true);
    }

    private static string L(string key, string fallback) =>
        LocalizationHub.Current?[key] ?? fallback;

    private async Task LoadAsync()
    {
        try
        {
            var skills = await _skills.ListAsync(CancellationToken.None);
            var batch = new List<SkillRow>();
            foreach (var skill in skills)
            {
                batch.Add(new SkillRow(skill));
            }

            _rows.ReplaceAll(batch);

            SetStatus(
                string.Format(
                    System.Globalization.CultureInfo.CurrentCulture,
                    _loadedFormat,
                    _rows.Count,
                    _skills.RootDirectory),
                error: false);
        }
        catch (Exception exception)
        {
            SetStatus(exception.Message, error: true);
        }
    }

    private async void OnToggleClick(object sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox check || check.DataContext is not SkillRow row)
        {
            return;
        }

        var enabled = check.IsChecked == true;
        row.Enabled = enabled;
        try
        {
            await _skills.SetEnabledAsync(row.Id, enabled, CancellationToken.None);
            SetStatus(
                string.Format(
                    System.Globalization.CultureInfo.CurrentCulture,
                    enabled ? _enabledFormat : _disabledFormat,
                    row.Id),
                error: false);
        }
        catch (Exception exception)
        {
            row.Enabled = !enabled;
            SetStatus(exception.Message, error: true);
        }
    }

    private async void OnRefreshClick(object sender, RoutedEventArgs e) =>
        await LoadAsync().ConfigureAwait(true);

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();

    private void SetStatus(string text, bool error)
    {
        StatusText.Text = text;
        StatusText.Foreground = error
            ? FindBrush("ErrorBrush", Brushes.IndianRed)
            : FindBrush("MutedForegroundBrush", Brushes.Gray);
    }

    private Brush FindBrush(string key, Brush fallback) =>
        TryFindResource(key) as Brush ?? fallback;

    private sealed class SkillRow : INotifyPropertyChanged
    {
        private bool _enabled;

        public SkillRow(AiSkillInfo skill)
        {
            Id = skill.Id;
            Title = $"{skill.Name} · {skill.Id} · v{skill.Version} · " +
                L(skill.BuiltIn ? "Dialog.AI.Builtin" : "Dialog.AI.UserSkill",
                    skill.BuiltIn ? "built-in" : "user");
            Description = skill.Description;
            Triggers = skill.Triggers.Count == 0
                ? string.Empty
                : L("Dialog.AI.Triggers", "triggers") + ": " + string.Join(", ", skill.Triggers);
            Error = skill.Error ?? string.Empty;
            _enabled = skill.Enabled;
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        public string Id { get; }

        public string Title { get; }

        public string Description { get; }

        public string Triggers { get; }

        public string Error { get; }

        public bool Enabled
        {
            get => _enabled;
            set
            {
                if (_enabled == value)
                {
                    return;
                }

                _enabled = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Enabled)));
            }
        }
    }
}