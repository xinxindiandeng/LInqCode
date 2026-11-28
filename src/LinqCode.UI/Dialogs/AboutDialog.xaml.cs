using System.Windows;
using LinqCode.UI.Localization;
using LinqCode.UI.Themes;

namespace LinqCode.UI.Dialogs;

public partial class AboutDialog : Window
{
    public AboutDialog()
    {
        InitializeComponent();
        ThemeManager.ApplyToWindow(this);
        var version = typeof(AboutDialog).Assembly.GetName().Version;
        var text = version is null ? string.Empty : version.ToString(3);
        VersionText.Text = LocalizationHub.Current?.Format("Dialog.About.Version", text)
            ?? "Version " + text;
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();
}
