using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using LinqCode.Abstractions.Ai;
using LinqCode.UI.Localization;
using LinqCode.UI.Themes;

namespace LinqCode.UI.Dialogs;

/// <summary>长期记忆编辑；替换与删除都要求确认，活动记忆不能删除。</summary>
public partial class AiMemoryDialog : Window
{
    private readonly IAiMemoryStore _memory;
    private readonly CompositeFormat _loadedFormat;
    private readonly CompositeFormat _replaceFormat;
    private readonly CompositeFormat _deleteFormat;
    private bool _loading;

    public AiMemoryDialog(IAiMemoryStore memory)
    {
        ArgumentNullException.ThrowIfNull(memory);
        InitializeComponent();
        ThemeManager.ApplyToWindow(this);
        _memory = memory;
        _loadedFormat = CompositeFormat.Parse(
            L("Dialog.AI.MemoryLoaded", "{0} memory files · limit {1} chars"));
        _replaceFormat = CompositeFormat.Parse(
            L("Dialog.AI.ConfirmReplace", "Replace memory '{0}'?"));
        _deleteFormat = CompositeFormat.Parse(
            L("Dialog.AI.ConfirmDelete", "Delete memory '{0}'?"));
        Loaded += async (_, _) => await ReloadAsync(null).ConfigureAwait(true);
    }

    private static string L(string key, string fallback) =>
        LocalizationHub.Current?[key] ?? fallback;

    private async Task ReloadAsync(string? selectName)
    {
        try
        {
            var memories = await _memory.ListAsync(CancellationToken.None);
            _loading = true;
            try
            {
                MemoryCombo.ItemsSource = memories
                    .Select(memory => new MemoryRow(memory))
                    .ToList();
                MemoryCombo.SelectedItem = (MemoryCombo.ItemsSource as IEnumerable<MemoryRow>)?
                    .FirstOrDefault(row => string.Equals(
                        row.Name,
                        selectName,
                        StringComparison.OrdinalIgnoreCase)) ??
                    (MemoryCombo.ItemsSource as IEnumerable<MemoryRow>)?
                    .FirstOrDefault(row => row.IsActive) ??
                    (MemoryCombo.ItemsSource as IEnumerable<MemoryRow>)?.FirstOrDefault();
            }
            finally
            {
                _loading = false;
            }

            await LoadSelectedAsync().ConfigureAwait(true);
            SetStatus(
                string.Format(
                    System.Globalization.CultureInfo.CurrentCulture,
                    _loadedFormat,
                    memories.Count,
                    _memory.MaxChars),
                error: false);
        }
        catch (Exception exception)
        {
            SetStatus(exception.Message, error: true);
        }
    }

    private async Task LoadSelectedAsync()
    {
        if (MemoryCombo.SelectedItem is not MemoryRow row)
        {
            ContentBox.Text = string.Empty;
            ActiveText.Text = string.Empty;
            return;
        }

        var content = await _memory.ReadAsync(row.Name, CancellationToken.None);
        ContentBox.Text = content ?? string.Empty;
        ActiveText.Text = row.IsActive ? L("Dialog.AI.Active", "Active") : string.Empty;
    }

    private async void OnMemorySelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_loading)
        {
            await LoadSelectedAsync().ConfigureAwait(true);
        }
    }

    private async void OnNewClick(object sender, RoutedEventArgs e)
    {
        var name = NewNameBox.Text.Trim();
        if (name.Length == 0)
        {
            SetStatus(L("Dialog.AI.NewNameRequired", "Enter a memory name."), error: true);
            return;
        }

        try
        {
            await _memory.WriteAsync(name, string.Empty, append: false, CancellationToken.None);
            NewNameBox.Clear();
            await ReloadAsync(name).ConfigureAwait(true);
            SetStatus(L("Dialog.AI.MemoryCreated", "Memory created."), error: false);
        }
        catch (Exception exception)
        {
            SetStatus(exception.Message, error: true);
        }
    }

    private async void OnSaveClick(object sender, RoutedEventArgs e)
    {
        if (MemoryCombo.SelectedItem is not MemoryRow row)
        {
            return;
        }

        var content = ContentBox.Text;
        var existing = await _memory.ReadAsync(row.Name, CancellationToken.None);
        if (!string.IsNullOrWhiteSpace(existing) &&
            !string.Equals(existing, content, StringComparison.Ordinal))
        {
            var confirm = MessageBox.Show(
                this,
                string.Format(
                    System.Globalization.CultureInfo.CurrentCulture,
                    _replaceFormat,
                    row.Name),
                L("Dialog.AI.MemoryTitle", "AI Memory"),
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);
            if (confirm != MessageBoxResult.Yes)
            {
                return;
            }
        }

        await WriteAsync(row.Name, content, append: false).ConfigureAwait(true);
    }

    private async void OnAppendClick(object sender, RoutedEventArgs e)
    {
        if (MemoryCombo.SelectedItem is not MemoryRow row)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(ContentBox.Text))
        {
            SetStatus(L("Dialog.AI.ContentRequired", "Content is empty."), error: true);
            return;
        }

        await WriteAsync(row.Name, ContentBox.Text, append: true).ConfigureAwait(true);
    }

    private async Task WriteAsync(string name, string content, bool append)
    {
        try
        {
            await _memory.WriteAsync(name, content, append, CancellationToken.None);
            await ReloadAsync(name).ConfigureAwait(true);
            SetStatus(
                append
                    ? L("Dialog.AI.MemoryAppended", "Memory appended.")
                    : L("Dialog.AI.MemorySaved", "Memory saved."),
                error: false);
        }
        catch (Exception exception)
        {
            SetStatus(exception.Message, error: true);
        }
    }

    private async void OnSetActiveClick(object sender, RoutedEventArgs e)
    {
        if (MemoryCombo.SelectedItem is not MemoryRow row)
        {
            return;
        }

        try
        {
            await _memory.SetActiveAsync(row.Name, CancellationToken.None);
            await ReloadAsync(row.Name).ConfigureAwait(true);
            SetStatus(L("Dialog.AI.MemoryActive", "Active memory changed."), error: false);
        }
        catch (Exception exception)
        {
            SetStatus(exception.Message, error: true);
        }
    }

    private async void OnDeleteClick(object sender, RoutedEventArgs e)
    {
        if (MemoryCombo.SelectedItem is not MemoryRow row)
        {
            return;
        }

        var confirm = MessageBox.Show(
            this,
            string.Format(
                System.Globalization.CultureInfo.CurrentCulture,
                _deleteFormat,
                row.Name),
            L("Dialog.AI.MemoryTitle", "AI Memory"),
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (confirm != MessageBoxResult.Yes)
        {
            return;
        }

        try
        {
            await _memory.DeleteAsync(row.Name, CancellationToken.None);
            await ReloadAsync(null).ConfigureAwait(true);
            SetStatus(L("Dialog.AI.MemoryDeleted", "Memory deleted."), error: false);
        }
        catch (Exception exception)
        {
            SetStatus(exception.Message, error: true);
        }
    }

    private void SetStatus(string text, bool error)
    {
        StatusText.Text = text;
        StatusText.Foreground = error
            ? FindBrush("ErrorBrush", Brushes.IndianRed)
            : FindBrush("MutedForegroundBrush", Brushes.Gray);
    }

    private Brush FindBrush(string key, Brush fallback) =>
        TryFindResource(key) as Brush ?? fallback;

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();

    private sealed record MemoryRow(string Name, bool IsActive, string Label)
    {
        public MemoryRow(AiMemoryInfo info)
            : this(
                info.Name,
                info.IsActive,
                info.Name +
                (info.IsActive ? " · " + L("Dialog.AI.Active", "Active") : string.Empty) +
                " · " + info.Length.ToString(System.Globalization.CultureInfo.CurrentCulture) +
                " " + L("Dialog.AI.Chars", "chars"))
        {
        }
    }
}