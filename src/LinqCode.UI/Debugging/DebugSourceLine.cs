using System.Collections.ObjectModel;
using System.Text;
using System.Windows;
using System.Windows.Input;
using LinqCode.Abstractions.Collections;
using LinqCode.Abstractions.Debugging;
using LinqCode.Localization;
using LinqCode.UI.Mvvm;
using LinqCode.UI.Shell;

namespace LinqCode.UI.Debugging;

public sealed class DebugSourceLine : ObservableObject
{
    private bool _isCurrent;

    public DebugSourceLine(int number, string text)
    {
        Number = number;
        Text = text;
    }

    public int Number { get; }

    public string Text { get; }

    public bool IsCurrent
    {
        get => _isCurrent;
        set => SetProperty(ref _isCurrent, value);
    }
}
