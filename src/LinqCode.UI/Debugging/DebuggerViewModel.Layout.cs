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

public sealed partial class DebuggerViewModel
{
    /// <summary>输出区是否展开；折叠后源码/堆栈区拿回整块高度。</summary>
    public bool IsOutputVisible
    {
        get => _isOutputVisible;
        set => SetProperty(ref _isOutputVisible, value);
    }

    public bool IsBreakpointsVisible
    {
        get => _isBreakpointsVisible;
        set
        {
            if (SetProperty(ref _isBreakpointsVisible, value))
            {
                NotifyLayout();
            }
        }
    }

    public bool IsCallStackVisible
    {
        get => _isCallStackVisible;
        set
        {
            if (SetProperty(ref _isCallStackVisible, value))
            {
                NotifyLayout();
            }
        }
    }

    public bool IsSourceVisible
    {
        get => _isSourceVisible;
        set
        {
            if (SetProperty(ref _isSourceVisible, value))
            {
                NotifyLayout();
            }
        }
    }

    public bool IsLocalsVisible
    {
        get => _isLocalsVisible;
        set
        {
            if (SetProperty(ref _isLocalsVisible, value))
            {
                NotifyLayout();
            }
        }
    }

    /// <summary>左列整体是否占位（断点/调用堆栈都隐藏时收掉整列）。</summary>
    public bool IsLeftColumnVisible => IsBreakpointsVisible || IsCallStackVisible;

    public bool ShowLeftSplitter => IsLeftColumnVisible && IsSourceVisible;

    public bool ShowRightSplitter => IsSourceVisible && IsLocalsVisible;

    public bool ShowStackSplitter => IsBreakpointsVisible && IsCallStackVisible;

    private void NotifyLayout()
    {
        OnPropertyChanged(nameof(IsLeftColumnVisible));
        OnPropertyChanged(nameof(ShowLeftSplitter));
        OnPropertyChanged(nameof(ShowRightSplitter));
        OnPropertyChanged(nameof(ShowStackSplitter));
    }
}
