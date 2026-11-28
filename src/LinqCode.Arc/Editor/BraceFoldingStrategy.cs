using AvaloniaEdit.Document;
using AvaloniaEdit.Editing;
using AvaloniaEdit.Folding;
using LinqCode.Core.Text;

namespace LinqCode.Arc.Editor;

/// <summary>按花括号层级生成折叠区域；扫描逻辑在 <see cref="BraceFoldScanner"/>，这里只做编辑器类型适配。</summary>
public sealed class BraceFoldingStrategy
{
    public void UpdateFoldings(FoldingManager manager, TextDocument document)
    {
        ArgumentNullException.ThrowIfNull(manager);
        ArgumentNullException.ThrowIfNull(document);

        var (folds, firstErrorOffset) = BraceFoldScanner.Scan(document.CreateSnapshot().Text);
        manager.UpdateFoldings(folds.Select(fold => new NewFolding(fold.Start, fold.End)), firstErrorOffset);
    }
}
