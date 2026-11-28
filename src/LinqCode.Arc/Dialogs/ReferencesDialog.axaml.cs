using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using LinqCode.Arc.Localization;
using LinqCode.Core.Queries;

namespace LinqCode.Arc.Dialogs;

/// <summary>
/// 「引用与属性」对话框：程序集引用、命名空间导入、命名空间排除三份清单。
/// </summary>
/// <remarks>
/// 对话框只负责展示与收集输入，所有判断（路径归一、命名空间校验、重复去重）都在
/// <see cref="ReferenceEditor"/> 里，WPF 版那个对话框用的是同一份逻辑。
/// </remarks>
public partial class ReferencesDialog : Window
{
    private readonly ReferenceEditor _editor;

    /// <summary>设计器与 XAML 加载用。</summary>
    public ReferencesDialog()
        : this(new QueryHeader(), null)
    {
    }

    public ReferencesDialog(QueryHeader header, string? queryDirectory)
    {
        InitializeComponent();
        _editor = new ReferenceEditor(header, queryDirectory);
        Refresh();
    }

    /// <summary>编辑结果；主窗口在用户点「确定」后把它写回文档头部。</summary>
    public ReferenceEditor Editor => _editor;

    private void Refresh()
    {
        ReferenceList.ItemsSource = _editor.References
            .Select(entry => new ReferenceRow(entry.Path, !entry.Exists))
            .ToList();
        NamespaceList.ItemsSource = _editor.Namespaces.ToList();
        ExcludedList.ItemsSource = _editor.RemovedNamespaces.ToList();

        var missing = _editor.DescribeMissing();
        StatusText.Text = missing is null
            ? string.Empty
            : ArcLocalizationHub.Current?.Format("Dialog.References.Missing", missing) ?? $"找不到：{missing}";
        StatusText.IsVisible = missing is not null;
    }

    private void OnAddReferenceClick(object? sender, RoutedEventArgs e) => _ = PickReferencesAsync();

    private async Task PickReferencesAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = ArcLocalizationHub.Current?["Dialog.References.Add"] ?? "添加程序集",
            AllowMultiple = true,
            FileTypeFilter =
            [
                new FilePickerFileType(ArcLocalizationHub.Current?["Dialog.References.Assemblies"] ?? "程序集")
                {
                    Patterns = ["*.dll", "*.exe"],
                },
            ],
        }).ConfigureAwait(true);

        var added = false;
        foreach (var file in files)
        {
            // 选中的是 Uri，转成本地路径再进模型：模型只认路径，不知道 IStorageFile 是什么。
            var path = file.TryGetLocalPath();
            if (path is not null && _editor.AddReference(path))
            {
                added = true;
            }
        }

        if (added)
        {
            Refresh();
        }
    }

    private void OnRemoveReferenceClick(object? sender, RoutedEventArgs e)
    {
        if (ReferenceList.SelectedItem is not ReferenceRow row)
        {
            return;
        }

        _editor.RemoveReference(row.Path);
        Refresh();
    }

    private void OnAddNamespaceClick(object? sender, RoutedEventArgs e) => AddNamespace();

    private void OnNamespaceKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
        {
            return;
        }

        AddNamespace();
        e.Handled = true;
    }

    private void AddNamespace()
    {
        if (ReferenceEditor.NormalizeNamespace(NamespaceBox.Text) is null)
        {
            // 校验放在模型里，这里只负责提示：写进头部再让编译报错，用户得到的信息更少。
            StatusText.Text = ArcLocalizationHub.Current?["Dialog.References.InvalidNamespace"] switch
            {
                { Length: > 0 } text => text,
                _ => "不是合法的命名空间名。",
            };
            StatusText.IsVisible = true;
            return;
        }

        _editor.AddNamespace(NamespaceBox.Text!);
        NamespaceBox.Text = string.Empty;
        Refresh();
    }

    private void OnRemoveNamespaceClick(object? sender, RoutedEventArgs e) => RemoveNamespace(NamespaceList.SelectedItem as string);

    private void OnNamespaceDoubleTapped(object? sender, TappedEventArgs e) =>
        RemoveNamespace(NamespaceList.SelectedItem as string);

    private void RemoveNamespace(string? name)
    {
        if (name is null)
        {
            return;
        }

        _editor.RemoveNamespace(name);
        Refresh();
    }

    private void OnExcludedDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (ExcludedList.SelectedItem is not string name)
        {
            return;
        }

        _editor.RemoveRemovedNamespace(name);
        Refresh();
    }

    private void OnOkClick(object? sender, RoutedEventArgs e) => Close(true);

    private void OnCancelClick(object? sender, RoutedEventArgs e) => Close(false);
}
