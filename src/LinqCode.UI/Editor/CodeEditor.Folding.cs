using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Folding;
using ICSharpCode.AvalonEdit.Highlighting;
using LinqCode.Abstractions.Semantic;
using LinqCode.Abstractions.Snippets;
using LinqCode.Core.Text;
using TextSearch = LinqCode.Core.Text.TextSearch;
using LinqCode.UI.Dialogs;
using LinqCode.UI.Themes;

namespace LinqCode.UI.Editor;

public partial class CodeEditor
{
    private void ScheduleFolding()
    {
        _foldingTimer.Stop();
        _foldingTimer.Start();
    }

    private void OnFoldingTimerTick(object? sender, EventArgs e)
    {
        _foldingTimer.Stop();
        UpdateFoldings();
    }

    private void UpdateFoldings()
    {
        if (_foldingManager is null)
        {
            return;
        }

        _foldingStrategy.UpdateFoldings(_foldingManager, EditorBox.Document);
    }

    /// <summary>大纲：切换光标所在块的折叠状态；光标不在任何块里时什么也不做。</summary>
    public void ToggleFold()
    {
        if (_foldingManager is null)
        {
            return;
        }

        // 嵌套时切换最内层：用户关心的是光标贴着的那个块，不是包住它的大括号。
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

    private static bool IsNestedIn(FoldingSection inner, FoldingSection outer) =>
        !ReferenceEquals(inner, outer)
        && outer.StartOffset <= inner.StartOffset
        && outer.EndOffset >= inner.EndOffset;

}
