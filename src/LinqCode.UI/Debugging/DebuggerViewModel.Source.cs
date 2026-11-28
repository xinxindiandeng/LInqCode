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
    /// <summary>双击调用栈帧：把编辑器定位到该帧所在行（宿主内部帧的行号越界时由 GoToLine 自行忽略）。</summary>
    public void ActivateFrame(DebugFrameItem? frame)
    {
        if (frame is { Line: > 0 } && _tab is { } tab)
        {
            Navigate(tab, frame.Line);
        }
    }

    /// <summary>双击断点列表项：把编辑器定位到断点行。</summary>
    public void ActivateBreakpoint(DebugBreakpointItem? breakpoint)
    {
        if (breakpoint is not null && _tab is { } tab)
        {
            Navigate(tab, breakpoint.Line);
        }
    }

    private static void Navigate(QueryTabViewModel tab, int line)
    {
        // 先归零再赋值：同一行重复双击也要重新定位（DP 值不变不会触发回调）。
        tab.NavigationLine = 0;
        tab.NavigationLine = line;
    }

    private void LoadSource(QueryTabViewModel tab)
    {
        var lines = tab.Code.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var rows = new List<DebugSourceLine>(lines.Length);
        for (var i = 0; i < lines.Length; i++)
        {
            rows.Add(new DebugSourceLine(i + 1, lines[i]));
        }

        SourceLines.ReplaceAll(rows);
    }
}
