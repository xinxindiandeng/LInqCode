using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using LinqCode.Arc.Assets;
using LinqCode.Arc.Dialogs;
using LinqCode.Arc.Diagnostics;
using LinqCode.Arc.Localization;
using LinqCode.Arc.Services.Documents;
using LinqCode.Arc.Services.Mvvm;
using LinqCode.Arc.Services.Plugins;
using LinqCode.Core.Tools;

// TKCode.Arc 里也有 Button（它的设计系统按钮），与 Avalonia.Controls.Button 同名；
// 这里只需要主题接口，用别名引进来，避免每个类型前都写全名。
using ArcAppearance = TKCode.Arc.ArcAppearance;
using ArcTheme = TKCode.Arc.ArcTheme;

namespace LinqCode.Arc.Shell;

public partial class MainWindow
{
    private void OnGoToPreviousMemberClick(object? sender, RoutedEventArgs e) =>
        _ = (ActiveDocumentPane()?.GoToPreviousMemberAsync() ?? Task.CompletedTask);

    /// <summary>NuGet 管理器只改文件头；还原仍走运行前那一步。</summary>
    /// <summary>
    /// 引用与属性（F4）：程序集引用 / 命名空间导入 / 排除项。
    /// </summary>
    /// <remarks>
    /// 对话框拿的是头部**副本**，用户点确定才写回；取消时原文档一个字节都不动。
    /// 写回走 <see cref="ArcDocument.EditHeader"/>，那里统一负责把头部落回编辑器文本。
    /// </remarks>
    private async void OnReferencesClick(object? sender, RoutedEventArgs e)
    {
        if (_shell?.Documents.SelectedDocument is not { } document)
        {
            return;
        }

        var directory = document.FilePath is { Length: > 0 } path
            ? Path.GetDirectoryName(path)
            : null;
        var dialog = new ReferencesDialog(document.HeaderSnapshot, directory);
        if (await dialog.ShowDialog<bool>(this).ConfigureAwait(true))
        {
            document.EditHeader(dialog.Editor.ApplyTo);
        }
    }

    private async void OnNuGetManagerClick(object? sender, RoutedEventArgs e)
    {
        if (_shell?.Documents.SelectedDocument is not { } document)
        {
            return;
        }

        if (document.PackageRestorer is not { } restorer)
        {
            await MessageDialog.ShowAsync(this, ArcLocalizationHub.Current?["Dialog.NuGet.NoRestorer"]
                ?? "当前组合根没有配置 NuGet 还原器。").ConfigureAwait(true);
            return;
        }

        var dialog = new NuGetManagerDialog(restorer, document);
        await dialog.ShowDialog(this).ConfigureAwait(true);
    }

    private async Task GoToLineAsync()
    {
        if (ActiveDocumentPane() is not { } pane)
        {
            return;
        }

        var prompt = ArcLocalizationHub.Current?.Format("Dialog.GoToLine.Range", pane.LineCount)
            ?? $"行号（1–{pane.LineCount}）";
        var dialog = new InputDialog(
            ArcLocalizationHub.Current?["Dialog.GoToLine.Title"] ?? "转到行",
            prompt);
        var input = await dialog.ShowDialog<string?>(this).ConfigureAwait(true);
        if (input is null)
        {
            return;
        }

        if (!int.TryParse(input, out var line))
        {
            ShowError(ArcLocalizationHub.Current?["Dialog.GoToLine.Invalid"] ?? "请输入有效的行号。");
            return;
        }

        pane.GoToLine(line);
    }

}
