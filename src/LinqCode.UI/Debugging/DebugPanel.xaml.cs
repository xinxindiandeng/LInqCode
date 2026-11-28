using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace LinqCode.UI.Debugging;

public partial class DebugPanel : System.Windows.Controls.UserControl
{
    public static readonly DependencyProperty DebuggerProperty = DependencyProperty.Register(
        nameof(Debugger),
        typeof(DebuggerViewModel),
        typeof(DebugPanel),
        new PropertyMetadata(null, OnDebuggerChanged));

    public DebugPanel()
    {
        InitializeComponent();
        // 输出是只读控制台：每次追加后贴到底部，省掉手写绑定行为。
        OutputBox.TextChanged += (_, _) => OutputBox.ScrollToEnd();
    }

    public DebuggerViewModel? Debugger
    {
        get => (DebuggerViewModel?)GetValue(DebuggerProperty);
        set => SetValue(DebuggerProperty, value);
    }

    private static void OnDebuggerChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var panel = (DebugPanel)d;
        if (e.OldValue is DebuggerViewModel previous)
        {
            previous.PropertyChanged -= panel.OnDebuggerPropertyChanged;
        }

        panel.DataContext = e.NewValue;

        if (e.NewValue is DebuggerViewModel current)
        {
            current.PropertyChanged += panel.OnDebuggerPropertyChanged;
        }
    }

    /// <summary>暂停到新执行行时把源码视图滚到该行。</summary>
    private void OnDebuggerPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(DebuggerViewModel.ExecutionLine)
            || Debugger is not { ExecutionLine: > 0 } debugger)
        {
            return;
        }

        var index = debugger.ExecutionLine - 1;
        if (index < SourceList.Items.Count)
        {
            SourceList.ScrollIntoView(SourceList.Items[index]);
        }
    }

    private void OnFrameDoubleClick(object sender, MouseButtonEventArgs e) =>
        Debugger?.ActivateFrame(Debugger.SelectedFrame);

    private void OnBreakpointDoubleClick(object sender, MouseButtonEventArgs e) =>
        Debugger?.ActivateBreakpoint(BreakpointList.SelectedItem as DebugBreakpointItem);

    private void OnPanelsMenuClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { ContextMenu: { } menu } button)
        {
            menu.PlacementTarget = button;
            menu.IsOpen = true;
        }
    }
}
