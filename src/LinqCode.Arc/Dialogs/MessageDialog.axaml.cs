using Avalonia.Controls;
using Avalonia.Interactivity;

namespace LinqCode.Arc.Dialogs;

/// <summary>单按钮提示；错误与操作结果共用，避免每处各造一个空白窗口。</summary>
public partial class MessageDialog : Window
{
    public MessageDialog()
        : this(string.Empty)
    {
    }

    public MessageDialog(string message)
    {
        InitializeComponent();
        MessageText.Text = message;
    }

    public static Task ShowAsync(Window owner, string message)
    {
        ArgumentNullException.ThrowIfNull(owner);
        return new MessageDialog(message).ShowDialog(owner);
    }

    private void OnOkClick(object? sender, RoutedEventArgs e) => Close();
}