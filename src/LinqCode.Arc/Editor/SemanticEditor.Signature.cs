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
    // ------------------------------------------------------------------ 参数提示

    private void ScheduleSignature()
    {
        var version = ++_signatureVersion;
        _ = ShowSignatureAfterDelayAsync(version);
    }

    private async Task ShowSignatureAfterDelayAsync(int version)
    {
        await Task.Delay(SignatureDelayMs).ConfigureAwait(true);
        if (version != _signatureVersion
            || _completion is not null
            || _document is not { SemanticService: { } service } document
            || document.IsSqlQuery)
        {
            return;
        }

        SignatureHelp help;
        try
        {
            help = await service
                .GetSignatureHelpAsync(document.CreateSnapshot(), _editor.CaretOffset, CancellationToken.None)
                .ConfigureAwait(true);
        }
        catch (Exception)
        {
            return;
        }

        if (version != _signatureVersion)
        {
            return;
        }

        if (help.IsEmpty)
        {
            CloseSignature();
            return;
        }

        CloseSignature();
        var window = new OverloadInsightWindow(_editor.TextArea)
        {
            Provider = new SignatureProvider(help),
        };
        window.Closed += (_, _) =>
        {
            if (ReferenceEquals(_signature, window))
            {
                _signature = null;
            }
        };
        window.Show();
        _signature = window;
    }

    private void CloseSignature() => _signature?.Hide();

    /// <summary>参数提示的数据源：窗口在构造时取一次当前值，所以每次刷新重建窗口而不是改属性。</summary>
    private sealed class SignatureProvider(SignatureHelp help) : IOverloadProvider
    {
        private int _selectedIndex = Math.Max(0, help.ActiveSignature);

        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;

        public int SelectedIndex
        {
            get => _selectedIndex;
            set
            {
                if (_selectedIndex == value)
                {
                    return;
                }

                _selectedIndex = value;
                PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(SelectedIndex)));
            }
        }

        public int Count => help.Signatures.Count;

        public string CurrentIndexText => $"{Math.Clamp(SelectedIndex, 0, Count - 1) + 1} / {Count}";

        public object CurrentHeader => help.Signatures[Math.Clamp(SelectedIndex, 0, Count - 1)].Signature;

        public object CurrentContent =>
            help.Signatures[Math.Clamp(SelectedIndex, 0, Count - 1)].Documentation ?? string.Empty;
    }
}
