using Avalonia.Controls;
using Avalonia.Interactivity;

namespace LinqCode.Arc.Dialogs;

/// <summary>单行文本输入；转到行与查找共用，关闭时返回 null 表示取消。</summary>
public partial class InputDialog : Window
{
    public InputDialog()
        : this(string.Empty, string.Empty, string.Empty)
    {
    }

    public InputDialog(string title, string prompt, string initialValue = "")
    {
        InitializeComponent();
        Title = title;
        PromptText.Text = prompt;
        ValueBox.Text = initialValue;
        Opened += (_, _) =>
        {
            ValueBox.Focus();
            ValueBox.SelectAll();
        };
    }

    private void OnConfirmClick(object? sender, RoutedEventArgs e) =>
        Close(ValueBox.Text?.Trim() ?? string.Empty);
}
