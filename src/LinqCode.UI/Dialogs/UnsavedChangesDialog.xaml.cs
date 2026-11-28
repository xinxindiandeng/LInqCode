using System.Windows;

namespace LinqCode.UI.Dialogs;

public enum UnsavedChangesChoice
{
    Save,
    Discard,
    Cancel,
}

/// <summary>关闭未保存标签页时的三选一确认（保存 / 放弃 / 取消），跟随应用主题。</summary>
public partial class UnsavedChangesDialog : Window
{
    public UnsavedChangesDialog(string message)
    {
        InitializeComponent();
        MessageText.Text = message;
    }

    public UnsavedChangesChoice Choice { get; private set; } = UnsavedChangesChoice.Cancel;

    private void OnSaveClick(object sender, RoutedEventArgs e) => Complete(UnsavedChangesChoice.Save);

    private void OnDiscardClick(object sender, RoutedEventArgs e) => Complete(UnsavedChangesChoice.Discard);

    private void Complete(UnsavedChangesChoice choice)
    {
        Choice = choice;
        DialogResult = true;
    }
}
