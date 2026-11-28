using Avalonia.Controls;
using Avalonia.Interactivity;

namespace LinqCode.Arc.Dialogs;

public enum UnsavedChangesChoice
{
    Cancel,
    Save,
    Discard,
}

/// <summary>关闭脏文档前的三选一：保存 / 放弃 / 取消。</summary>
public partial class UnsavedChangesDialog : Window
{
    public UnsavedChangesDialog()
        : this(string.Empty)
    {
    }

    public UnsavedChangesDialog(string message)
    {
        InitializeComponent();
        MessageText.Text = message;
    }

    public UnsavedChangesChoice Choice { get; private set; } = UnsavedChangesChoice.Cancel;

    private void OnSaveClick(object? sender, RoutedEventArgs e) => Complete(UnsavedChangesChoice.Save);

    private void OnDiscardClick(object? sender, RoutedEventArgs e) => Complete(UnsavedChangesChoice.Discard);

    private void Complete(UnsavedChangesChoice choice)
    {
        Choice = choice;
        Close(true);
    }
}
