using System.Collections.ObjectModel;
using System.Text;
using System.Windows;
using System.Windows.Input;
using LinqCode.Abstractions.Collections;
using LinqCode.Abstractions.Debugging;
using LinqCode.Localization;
using LinqCode.UI.Localization;
using LinqCode.UI.Mvvm;
using LinqCode.UI.Shell;

namespace LinqCode.UI.Debugging;

public sealed class DebugFrameItem
{
    public DebugFrameItem(DebugStackFrame frame, int index)
    {
        Id = frame.Id;
        Name = frame.Name;
        FilePath = frame.FilePath;
        Line = frame.Line;
        Index = index;
    }

    public int Id { get; }

    public string Name { get; }

    public string? FilePath { get; }

    public int Line { get; }

    /// <summary>栈序号（0 为当前帧），dnspy 风格显示在左侧。</summary>
    public int Index { get; }

    public bool IsTop => Index == 0;

    /// <summary>1 基栈序号，仅用于展示。</summary>
    public int Number => Index + 1;

    /// <summary>位置列：无源码的宿主内部帧显示 [外部代码]。</summary>
    public string Location => Line > 0
        ? $"{System.IO.Path.GetFileName(FilePath)}:{Line}"
        : string.IsNullOrEmpty(FilePath)
            ? LocalizationHub.Current?["Debug.ExternalCode"] ?? "[外部代码]"
            : string.Empty;

    public string Display => Line > 0 ? $"{Name}  :{Line}" : Name;
}
