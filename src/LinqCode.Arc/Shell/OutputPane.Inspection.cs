using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using LinqCode.Arc.Localization;
using LinqCode.Arc.Platform;
using LinqCode.Arc.Rendering;
using LinqCode.Arc.Services.Debugging;
using LinqCode.Arc.Services.Output;
using LinqCode.Arc.Services.Results;
using LinqCode.Core.Charts;
using LinqCode.Core.Results;
using LinqCode.Localization;

namespace LinqCode.Arc.Shell;

public partial class OutputPane
{
    private void OnInspectionChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(InspectionModel.ShowCSharp):
                ApplyPaneVisibility();
                break;

            case nameof(InspectionModel.ShowNative):
                ApplyPaneVisibility();
                if (_output?.Inspection is { ShowNative: true, HasNativeInspection: false })
                {
                    // 初次载入没打开原生栏时不会去起宿主；用户这时勾上才补一次。
                    _ = _output.Inspection.LoadNativeAsync();
                }

                break;

            case nameof(InspectionModel.CSharpLines) or nameof(InspectionModel.IlLines)
                or nameof(InspectionModel.NativeLines):
                // 行集合是整表替换的：ListBox 重建 ItemsSource 时会把 SelectedIndex 复位成 -1，
                // 而复位发生在绑定重建之后，模型那次「选中第 0 行」的通知已经被吞掉
                // （症状：C# 栏有高亮，IL 栏没有）。等这一轮布局跑完再补一次。
                Dispatcher.UIThread.Post(ApplySelection, DispatcherPriority.Background);
                break;

            default:
                break;
        }
    }

    /// <summary>把模型里的三个选中索引补给三个列表（只在真不一致时写，避免自我触发）。</summary>
    private void ApplySelection()
    {
        var inspection = _output?.Inspection;
        if (inspection is null)
        {
            return;
        }

        if (CSharpList.SelectedIndex != inspection.SelectedCSharpIndex)
        {
            CSharpList.SelectedIndex = inspection.SelectedCSharpIndex;
            ScrollToSelection(CSharpList, inspection.SelectedCSharpIndex);
        }

        if (IlList.SelectedIndex != inspection.SelectedIlIndex)
        {
            IlList.SelectedIndex = inspection.SelectedIlIndex;
            ScrollToSelection(IlList, inspection.SelectedIlIndex);
        }

        if (NativeList.SelectedIndex != inspection.SelectedNativeIndex)
        {
            NativeList.SelectedIndex = inspection.SelectedNativeIndex;
            ScrollToSelection(NativeList, inspection.SelectedNativeIndex);
        }
    }

    /// <summary>跨方法同步时目标行可能在视口外，跟着滚过去才看得到「三栏对齐」。</summary>
    private static void ScrollToSelection(ListBox list, int index)
    {
        if (index >= 0)
        {
            list.ScrollIntoView(index);
        }
    }

    /// <summary>
    /// 三栏的显示/隐藏。列宽收成 0 而不是只把控件藏起来：
    /// 藏了控件但列还在，右边会留一块空白，看起来像加载失败。
    /// </summary>
    private void ApplyPaneVisibility()
    {
        if (_output is null)
        {
            return;
        }

        var showCSharp = _output.Inspection.ShowCSharp;
        var showNative = _output.Inspection.ShowNative;

        CSharpPane.IsVisible = showCSharp;
        CSharpSplitter.IsVisible = showCSharp && showNative;
        NativePane.IsVisible = showNative;
        NativeSplitter.IsVisible = showCSharp && showNative;

        PaneGrid.ColumnDefinitions[0].Width = showCSharp ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        PaneGrid.ColumnDefinitions[1].Width = showCSharp && showNative ? new GridLength(5) : new GridLength(0);
        PaneGrid.ColumnDefinitions[2].Width = showCSharp && showNative
            ? new GridLength(1, GridUnitType.Star)
            : new GridLength(0);
        PaneGrid.ColumnDefinitions[3].Width = showCSharp && showNative ? new GridLength(5) : new GridLength(0);
        PaneGrid.ColumnDefinitions[4].Width = showNative ? new GridLength(1, GridUnitType.Star) : new GridLength(0);

        // 只剩一栏时它要占满：中间那栏的 * 已经归零，左边那栏自然撑开。
        if (showCSharp && !showNative)
        {
            PaneGrid.ColumnDefinitions[0].Width = new GridLength(1, GridUnitType.Star);
        }

        if (showNative && !showCSharp)
        {
            PaneGrid.ColumnDefinitions[4].Width = new GridLength(1, GridUnitType.Star);
        }
    }
}
