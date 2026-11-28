using System.Windows;
using System.Windows.Input;
using LinqCode.Core.Queries;
using LinqCode.UI.Localization;

namespace LinqCode.UI.Dialogs;

/// <summary>
/// 「引用与属性」对话框：程序集引用、命名空间导入、命名空间排除三份清单。
/// </summary>
/// <remarks>
/// 与 Avalonia 版那个对话框共用 <see cref="ReferenceEditor"/>：路径归一、命名空间校验、
/// 清单互斥关系都在那里，这里只做展示与文件选择。
/// </remarks>
public partial class ReferencesDialog : Window
{
    private readonly ReferenceEditor _editor;

    public ReferencesDialog(QueryHeader header, string? queryDirectory)
    {
        InitializeComponent();
        _editor = new ReferenceEditor(header, queryDirectory);
        Refresh();
    }

    /// <summary>编辑结果；主窗口在用户点「确定」后把它写回页签的文档头部。</summary>
    public ReferenceEditor Editor => _editor;

    private void Refresh()
    {
        ReferenceList.ItemsSource = _editor.References
            .Select(entry => new ReferenceRow(entry.Path, !entry.Exists))
            .ToList();
        NamespaceList.ItemsSource = _editor.Namespaces.ToList();
        ExcludedList.ItemsSource = _editor.RemovedNamespaces.ToList();

        var missing = _editor.DescribeMissing();
        StatusText.Text = missing is null ? string.Empty : Format("Dialog.References.Missing", missing);
        StatusText.Visibility = missing is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OnAddReferenceClick(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Multiselect = true,
            Filter = $"{L("Dialog.References.Assemblies")}|*.dll;*.exe|{L("Dialog.Filter.AllFiles")}|*.*",
        };

        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        var added = false;
        foreach (var file in dialog.FileNames)
        {
            // 模型负责把同目录内的绝对路径改写成相对写法，这里只管原样喂进去。
            added |= _editor.AddReference(file);
        }

        if (added)
        {
            Refresh();
        }
    }

    private void OnRemoveReferenceClick(object sender, RoutedEventArgs e)
    {
        if (ReferenceList.SelectedItem is not ReferenceRow row)
        {
            return;
        }

        _editor.RemoveReference(row.Path);
        Refresh();
    }

    private void OnNamespaceKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
        {
            return;
        }

        AddNamespace();
        e.Handled = true;
    }

    private void OnAddNamespaceClick(object sender, RoutedEventArgs e) => AddNamespace();

    private void AddNamespace()
    {
        if (ReferenceEditor.NormalizeNamespace(NamespaceBox.Text) is null)
        {
            // 不合法的写法当场提示，别等到编译期才报一行看不懂的 CS0246。
            StatusText.Text = L("Dialog.References.InvalidNamespace");
            StatusText.Visibility = Visibility.Visible;
            return;
        }

        _editor.AddNamespace(NamespaceBox.Text!);
        NamespaceBox.Text = string.Empty;
        Refresh();
    }

    private void OnRemoveNamespaceClick(object sender, RoutedEventArgs e) => RemoveNamespace();

    private void OnNamespaceDoubleClick(object sender, MouseButtonEventArgs e) => RemoveNamespace();

    private void RemoveNamespace()
    {
        if (NamespaceList.SelectedItem is not string name)
        {
            return;
        }

        _editor.RemoveNamespace(name);
        Refresh();
    }

    private void OnExcludedDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (ExcludedList.SelectedItem is not string name)
        {
            return;
        }

        _editor.RemoveRemovedNamespace(name);
        Refresh();
    }

    private void OnOkClick(object sender, RoutedEventArgs e) => DialogResult = true;

    private void OnCancelClick(object sender, RoutedEventArgs e) => DialogResult = false;

    /// <summary>取词；缺键时用键名兜底，界面上不出现空白。</summary>
    private static string L(string key) => LocalizationHub.Current?[key] ?? key;

    /// <summary>带占位符的取词。</summary>
    private static string Format(string key, params object[] args) =>
        LocalizationHub.Current?.Format(key, args) ?? string.Format(System.Globalization.CultureInfo.CurrentCulture, key, args);
}
