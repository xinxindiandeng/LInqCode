using System.Windows;

namespace LinqCode.UI.Dialogs;

/// <summary>主题化的是/否确认框（默认"否"），替代系统 MessageBox 在深色主题下的突兀白底。</summary>
public partial class ConfirmationDialog : Window
{
    public ConfirmationDialog(string title, string message)
    {
        InitializeComponent();
        Title = title;
        MessageText.Text = message;
    }

    private void OnYesClick(object sender, RoutedEventArgs e) => DialogResult = true;
}
