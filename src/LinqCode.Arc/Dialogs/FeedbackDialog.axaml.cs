using System.IO;
using System.Text;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using LinqCode.Arc.Localization;
using LinqCode.Arc.Platform;
using LinqCode.Arc.Services.Help;

namespace LinqCode.Arc.Dialogs;

/// <summary>
/// 反馈对话框：填写描述 → 预览脱敏报告 → 复制或保存。
/// 报告由服务层 <see cref="ArcFeedback"/> 生成，界面不自己拼环境信息。
/// </summary>
public partial class FeedbackDialog : Window
{
    public FeedbackDialog()
    {
        InitializeComponent();
        UpdatePreview();
    }

    private static string Text(string key, string fallback) =>
        ArcLocalizationHub.Current?[key] ?? fallback;

    private void UpdatePreview() => PreviewBox.Text = ArcFeedback.BuildReport(DescriptionBox.Text);

    private void OnDescriptionChanged(object? sender, TextChangedEventArgs e) => UpdatePreview();

    private void OnCopyClick(object? sender, RoutedEventArgs e)
    {
        new AvaloniaClipboardBackend().SetText(PreviewBox.Text ?? string.Empty);
        StatusText.Text = Text("Dialog.Feedback.Copied", "Copied.");
    }

    private async void OnSaveClick(object? sender, RoutedEventArgs e)
    {
        var top = TopLevel.GetTopLevel(this);
        if (top is null)
        {
            return;
        }

        var title = Text("Dialog.Feedback.Save", "Save...");
        var file = await top.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = title,
            SuggestedFileName = "feedback.txt",
            DefaultExtension = "txt",
            FileTypeChoices =
            [
                new FilePickerFileType("Text") { Patterns = ["*.txt"] },
                new FilePickerFileType(Text("Dialog.Filter.AllFiles", "All files")) { Patterns = ["*"] },
            ],
        }).ConfigureAwait(true);

        if (file?.TryGetLocalPath() is not { Length: > 0 } path)
        {
            return;
        }

        try
        {
            await File.WriteAllTextAsync(path, PreviewBox.Text ?? string.Empty, new UTF8Encoding(false))
                .ConfigureAwait(true);
            StatusText.Text = Text("Dialog.Feedback.Saved", "Saved.");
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

    private void OnCloseClick(object? sender, RoutedEventArgs e) => Close();
}
