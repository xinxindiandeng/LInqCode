using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using AvaloniaEdit;
using AvaloniaEdit.Document;
using AvaloniaEdit.Editing;
using AvaloniaEdit.Folding;
using AvaloniaEdit.Rendering;
using LinqCode.Abstractions.Semantic;
using LinqCode.Abstractions.Snippets;
using LinqCode.Arc.Dialogs;
using LinqCode.Arc.Editor;
using LinqCode.Arc.Localization;
using LinqCode.Arc.Services.Documents;
using LinqCode.Core.Layout;
using LinqCode.Localization;

namespace LinqCode.Arc.Shell;

public partial class DocumentPane
{
    // ------------------------------------------------------------------ 大纲折叠
    // 与 WPF 端同一套语义：按花括号折叠，命令只有切换/顶层/全部/折叠到定义四条。

    /// <summary>大纲：切换光标所在块的折叠状态；光标不在任何块里时什么也不做。</summary>
    public void ToggleFold()
    {
        if (_foldingManager is null)
        {
            return;
        }

        var offset = EditorBox.CaretOffset;
        var target = _foldingManager.AllFoldings
            .Where(fold => fold.StartOffset <= offset && offset <= fold.EndOffset)
            .OrderBy(fold => fold.EndOffset - fold.StartOffset)
            .FirstOrDefault();

        if (target is not null)
        {
            target.IsFolded = !target.IsFolded;
        }
    }

    /// <summary>大纲：只折叠最外层区块。</summary>
    public void FoldTopLevel()
    {
        if (_foldingManager is null)
        {
            return;
        }

        var all = _foldingManager.AllFoldings.ToList();
        foreach (var fold in all.Where(fold => !all.Any(other => IsNestedIn(fold, other))))
        {
            fold.IsFolded = true;
        }
    }

    /// <summary>大纲：全部折叠 / 全部展开——只要还有展开的就全折，否则全展开。</summary>
    public void ToggleAllFolds()
    {
        if (_foldingManager is null)
        {
            return;
        }

        var all = _foldingManager.AllFoldings.ToList();
        var shouldFold = all.Any(fold => !fold.IsFolded);
        foreach (var fold in all)
        {
            fold.IsFolded = shouldFold;
        }
    }

    /// <summary>大纲：折叠到定义——把所有块折起来，只留每个块的起始行。</summary>
    public void FoldToDefinitions()
    {
        if (_foldingManager is null)
        {
            return;
        }

        foreach (var fold in _foldingManager.AllFoldings)
        {
            fold.IsFolded = true;
        }
    }

    private void ScheduleFolding()
    {
        if (_foldingTimer is null)
        {
            return;
        }

        _foldingTimer.Stop();
        _foldingTimer.Start();
    }

    private void UpdateFoldings()
    {
        if (_foldingManager is null)
        {
            return;
        }

        _foldingStrategy.UpdateFoldings(_foldingManager, EditorBox.Document);
    }

}
