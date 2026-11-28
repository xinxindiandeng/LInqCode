using System.Windows;
using System.Windows.Media;
using LinqCode.Abstractions.Connections;
using LinqCode.UI.Localization;
using LinqCode.UI.Themes;

namespace LinqCode.UI.Dialogs;

public partial class ConnectionDialog : Window
{
    private static readonly Brush SuccessBrush = new SolidColorBrush(Color.FromRgb(0x4E, 0xC9, 0xB0));
    private static readonly Brush FailureBrush = new SolidColorBrush(Color.FromRgb(0xF1, 0x4C, 0x4C));

    private readonly IConnectionRepository _repository;
    private readonly Func<ConnectionInfo, string?, ConnectionTestResult>? _tester;
    private readonly ConnectionInfo _connection;

    public ConnectionDialog(
        IReadOnlyList<ConnectionDriverOption> drivers,
        IConnectionRepository repository,
        ConnectionInfo? existing,
        Func<ConnectionInfo, string?, ConnectionTestResult>? tester)
    {
        ArgumentNullException.ThrowIfNull(drivers);
        ArgumentNullException.ThrowIfNull(repository);

        InitializeComponent();
        ThemeManager.ApplyToWindow(this);
        _repository = repository;
        _tester = tester;
        _connection = existing?.Clone() ?? new ConnectionInfo();

        DriverBox.ItemsSource = drivers;
        DriverBox.SelectedValue = MakeDriverSelection(drivers);
        NameBox.Text = _connection.Name;
        ConnectionStringBox.Text = _connection.ConnectionString ?? string.Empty;
        AttachFileBox.Text = _connection.AttachFile ?? string.Empty;

        Title = existing is null
            ? LocalizationHub.Current?["Dialog.Connection.NewTitle"] ?? "New Connection"
            : LocalizationHub.Current?["Dialog.Connection.EditTitle"] ?? "Edit Connection";
    }

    public ConnectionInfo? SavedConnection { get; private set; }

    private string? MakeDriverSelection(IReadOnlyList<ConnectionDriverOption> drivers)
    {
        if (!string.IsNullOrWhiteSpace(_connection.DriverId))
        {
            return _connection.DriverId;
        }

        return drivers.Count > 0 ? drivers[0].Id : null;
    }

    private ConnectionInfo BuildConnection()
    {
        var connection = _connection.Clone();
        connection.Name = NameBox.Text.Trim();
        connection.DriverId = DriverBox.SelectedValue as string ?? string.Empty;
        connection.ConnectionString = string.IsNullOrWhiteSpace(ConnectionStringBox.Text)
            ? null
            : ConnectionStringBox.Text.Trim();
        connection.AttachFile = string.IsNullOrWhiteSpace(AttachFileBox.Text)
            ? null
            : AttachFileBox.Text.Trim();
        return connection;
    }

    private async void OnTestClick(object sender, RoutedEventArgs e)
    {
        HideMessages();
        if (_tester is null)
        {
            ShowResult(false, LocalizationHub.Current?["Dialog.Connection.NoTester"]
                ?? "Connection testing is not available.");
            return;
        }

        var connection = BuildConnection();
        var password = ReadPassword();
        ShowResult(true, LocalizationHub.Current?["Dialog.Connection.Testing"] ?? "Testing...");

        try
        {
            var result = await Task.Run(() => _tester(connection, password)).ConfigureAwait(true);
            if (result.Success)
            {
                ShowResult(true, LocalizationHub.Current?["Dialog.Connection.TestSucceeded"]
                    ?? "Connection succeeded.");
            }
            else
            {
                ShowResult(false, LocalizationHub.Current?.Format(
                    "Dialog.Connection.TestFailed",
                    result.Error ?? string.Empty) ?? result.Error ?? "Connection failed.");
            }
        }
        catch (Exception ex)
        {
            ShowResult(false, LocalizationHub.Current?.Format("Dialog.Connection.TestFailed", ex.Message)
                ?? ex.Message);
        }
    }

    private async void OnSaveClick(object sender, RoutedEventArgs e)
    {
        HideMessages();
        var connection = BuildConnection();

        if (string.IsNullOrWhiteSpace(connection.Name))
        {
            ShowError(LocalizationHub.Current?["Dialog.Connection.NameRequired"] ?? "Name is required.");
            return;
        }

        if (string.IsNullOrWhiteSpace(connection.DriverId))
        {
            ShowError(LocalizationHub.Current?["Dialog.Connection.DriverRequired"] ?? "Select a driver.");
            return;
        }

        SaveButton.IsEnabled = false;
        try
        {
            await _repository.SaveAsync(connection, ReadPassword()).ConfigureAwait(true);
            SavedConnection = connection;
            DialogResult = true;
        }
        catch (SecretStoreUnavailableException)
        {
            ShowError(LocalizationHub.Current?["Dialog.Connection.SecretStoreUnavailable"]
                ?? "No secure secret store is available.");
        }
        catch (Exception ex)
        {
            ShowError(LocalizationHub.Current?.Format("Dialog.Connection.SaveFailed", ex.Message)
                ?? ex.Message);
        }
        finally
        {
            SaveButton.IsEnabled = true;
        }
    }

    private void OnBrowseClick(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = LocalizationHub.Current?["Dialog.Connection.AttachFile"] ?? "Database file",
            Filter = "SQLite (*.db;*.sqlite;*.db3)|*.db;*.sqlite;*.db3|All files (*.*)|*.*",
            CheckFileExists = true,
        };

        if (dialog.ShowDialog(this) == true)
        {
            AttachFileBox.Text = dialog.FileName;
        }
    }

    private string? ReadPassword()
    {
        var password = PasswordInput.Password;
        return string.IsNullOrEmpty(password) ? null : password;
    }

    private void HideMessages()
    {
        ErrorText.Visibility = Visibility.Collapsed;
        ResultText.Visibility = Visibility.Collapsed;
    }

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorText.Foreground = FailureBrush;
        ErrorText.Visibility = Visibility.Visible;
    }

    private void ShowResult(bool success, string message)
    {
        ResultText.Text = message;
        ResultText.Foreground = success ? SuccessBrush : FailureBrush;
        ResultText.Visibility = Visibility.Visible;
    }
}
