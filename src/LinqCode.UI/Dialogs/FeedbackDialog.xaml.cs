using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using LinqCode.Localization;
using LinqCode.Platform.Abstractions;
using LinqCode.UI.Themes;

namespace LinqCode.UI.Dialogs;

/// <summary>
/// 反馈对话框：用户填描述 → 预览脱敏报告 → 复制或保存。
/// 报告文本由宿主注入的 <c>buildReport</c> 生成（含系统事实与脱敏），本类不自己拼环境信息。
/// </summary>
public partial class FeedbackDialog : Window
{
    private readonly ILocalizer _localizer;
    private readonly Func<string?, string>? _buildReport;
    private readonly IFileDialogService? _dialogs;

    public FeedbackDialog(
        ILocalizer localizer,
        Func<string?, string>? buildReport,
        IFileDialogService? dialogs)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        InitializeComponent();
        ThemeManager.ApplyToWindow(this);
        _localizer = localizer;
        _buildReport = buildReport;
        _dialogs = dialogs;
        UpdatePreview();
    }

    private void UpdatePreview()
    {
        if (_buildReport is null)
        {
            PreviewBox.Text = _localizer["Dialog.Feedback.NoService"];
            CopyButton.IsEnabled = false;
            SaveButton.IsEnabled = false;
            return;
        }

        PreviewBox.Text = _buildReport(DescriptionBox.Text);
    }

    private void OnDescriptionChanged(object sender, TextChangedEventArgs e) => UpdatePreview();

    private void OnCopyClick(object sender, RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetText(PreviewBox.Text);
            StatusText.Text = _localizer["Dialog.Feedback.Copied"];
        }
        catch (COMException)
        {
            // 剪贴板被其它进程占用：保持原文可选中复制，不弹异常。
            StatusText.Text = _localizer["Dialog.Feedback.NoService"];
        }
    }

    private void OnSaveClick(object sender, RoutedEventArgs e)
    {
        if (_dialogs is null)
        {
            return;
        }

        var title = _localizer["Dialog.Feedback.Save"];
        var filter = title + " (*.txt)|*.txt|" + _localizer["Dialog.Filter.AllFiles"];
        var path = _dialogs.PickSaveFile(title, filter, "feedback.txt");
        if (path is null)
        {
            return;
        }

        try
        {
            File.WriteAllText(path, PreviewBox.Text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            StatusText.Text = _localizer["Dialog.Feedback.Saved"];
        }
        catch (IOException exception)
        {
            StatusText.Text = exception.Message;
        }
        catch (UnauthorizedAccessException exception)
        {
            StatusText.Text = exception.Message;
        }
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();
}
