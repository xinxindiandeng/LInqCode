using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using AvaloniaEdit;
using AvaloniaEdit.CodeCompletion;
using AvaloniaEdit.Document;
using AvaloniaEdit.Editing;
using LinqCode.Abstractions.Execution;
using LinqCode.Abstractions.Semantic;
using LinqCode.Arc.Dialogs;
using LinqCode.Arc.Localization;
using LinqCode.Arc.Services.Documents;
using LinqCode.Core.Text;

namespace LinqCode.Arc.Editor;

public sealed partial class SemanticEditor
{
    /// <summary>用键盘看当前符号的快速信息（Ctrl+I）；悬停版本见 <see cref="OnPointerMoved"/>。</summary>
    public async Task ShowQuickInfoAsync()
    {
        if (_document is not { SemanticService: { } service } document || document.IsSqlQuery)
        {
            return;
        }

        QuickInfoResult? info;
        try
        {
            info = await service
                .GetQuickInfoAsync(document.CreateSnapshot(), _editor.CaretOffset, CancellationToken.None)
                .ConfigureAwait(true);
        }
        catch (Exception)
        {
            return;
        }

        if (info is not null)
        {
            ShowQuickInfo(info, PlacementMode.Center);
        }
    }

    private void OnPointerMoved(object? sender, PointerEventArgs e)
    {
        if (_document?.SemanticService is null || _document.IsSqlQuery)
        {
            return;
        }

        var hoverPoint = e.GetPosition(_editor);
        var position = _editor.GetPositionFromPoint(hoverPoint);
        if (position is null)
        {
            return;
        }

        var offset = _editor.Document.GetOffset(position.Value.Location);
        if (_quickInfoOpen && offset >= _quickInfoOffset)
        {
            return;
        }

        var version = ++_hoverVersion;
        _ = ShowHoverInfoAsync(version, offset);
    }

    private async Task ShowHoverInfoAsync(int version, int offset)
    {
        try
        {
            await Task.Delay(HoverDelayMs).ConfigureAwait(true);
            if (version != _hoverVersion
                || _document is not { SemanticService: { } service } document
                || document.IsSqlQuery)
            {
                return;
            }

            var info = await service
                .GetQuickInfoAsync(document.CreateSnapshot(), offset, CancellationToken.None)
                .ConfigureAwait(true);
            if (version != _hoverVersion || info is null)
            {
                return;
            }

            var end = info.Start + Math.Max(1, info.Length);
            if (offset < info.Start || offset >= end)
            {
                return;
            }

            ShowQuickInfo(info, PlacementMode.Pointer);
        }
        catch (Exception)
        {
            // 悬停信息失败静默：它只是辅助，不该打断输入。
        }
    }

    private void ShowQuickInfo(QuickInfoResult info, PlacementMode placement)
    {
        var panel = new StackPanel { Spacing = 4, MaxWidth = 520 };
        panel.Children.Add(new TextBlock
        {
            Text = info.Text,
            FontFamily = new FontFamily("Cascadia Mono, Consolas, Menlo, monospace"),
            FontSize = 12,
        });

        if (!string.IsNullOrWhiteSpace(info.QualifiedName))
        {
            panel.Children.Add(new TextBlock { Text = info.QualifiedName, FontSize = 11, Opacity = 0.7 });
        }

        if (!string.IsNullOrWhiteSpace(info.Documentation))
        {
            panel.Children.Add(new TextBlock
            {
                Text = info.Documentation,
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
            });
        }

        if (!string.IsNullOrWhiteSpace(info.AssemblyName))
        {
            panel.Children.Add(new TextBlock { Text = info.AssemblyName, FontSize = 11, Opacity = 0.6 });
        }

        ToolTip.SetTip(_editor, panel);
        ToolTip.SetPlacement(_editor, placement);
        ToolTip.SetShowDelay(_editor, 0);
        ToolTip.SetIsOpen(_editor, true);
        _quickInfoOpen = true;
        _quickInfoOffset = info.Start;
    }

    private void CloseQuickInfo()
    {
        _hoverVersion++;
        if (!_quickInfoOpen)
        {
            return;
        }

        _quickInfoOpen = false;
        _quickInfoOffset = -1;
        ToolTip.SetIsOpen(_editor, false);
        ToolTip.SetTip(_editor, null);
    }
}
