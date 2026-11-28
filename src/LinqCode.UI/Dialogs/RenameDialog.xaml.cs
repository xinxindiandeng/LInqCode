using System.Windows;

namespace LinqCode.UI.Dialogs;

public partial class RenameDialog : Window
{
    public RenameDialog(string? initialName = null, string? title = null, string? prompt = null)
    {
        InitializeComponent();
        NameBox.Text = initialName ?? string.Empty;
        if (!string.IsNullOrWhiteSpace(title))
        {
            Title = title;
        }

        if (!string.IsNullOrWhiteSpace(prompt))
        {
            PromptText.Text = prompt;
        }

        Loaded += (_, _) =>
        {
            NameBox.Focus();
            NameBox.SelectAll();
        };
    }

    public string NewName => NameBox.Text.Trim();

    private void OnOkClick(object sender, RoutedEventArgs e)
    {
        if (NewName.Length == 0)
        {
            return;
        }

        DialogResult = true;
    }
}
