using Avalonia.Controls;
using Avalonia.Interactivity;

namespace LinqCode.Arc.Dialogs;

/// <summary>是/否确认；文案与标题由调用方给，避免为每种确认再长一个对话框类。</summary>
public partial class ConfirmDialog : Window
{
    public ConfirmDialog()
        : this(string.Empty, string.Empty)
    {
    }

    public ConfirmDialog(string title, string message, string? confirmText = null)
    {
        InitializeComponent();
        Title = title;
        MessageText.Text = message;
        if (!string.IsNullOrEmpty(confirmText))
        {
            ConfirmButton.Content = confirmText;
        }
    }

    private void OnConfirmClick(object? sender, RoutedEventArgs e) => Close(true);
}
