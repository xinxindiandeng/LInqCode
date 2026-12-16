using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using LinqCode.Arc.Localization;
using LinqCode.Arc.Services.Output;

namespace LinqCode.Arc.Controls;

public sealed partial class SyntaxGraphView : Control
{
    // 视口：换数据、适应窗口、缩放、定位到某行。缩放与平移共用一个 viewport 对象。
    /// <summary>替换整张图：重新布局并按当前视口自适应缩放。</summary>
    public void SetNodes(IReadOnlyList<SyntaxGraphNode> nodes)
    {
        _layout = SyntaxGraphLayout.Build(nodes, MeasureLabel);
        _labels.Clear();
        _hoverRow = -1;
        FitToView();
    }

    public void FitToView()
    {
        _viewport.Fit(
            _layout.IsEmpty ? 0 : _layout.ExtentWidth,
            _layout.IsEmpty ? 0 : _layout.ExtentHeight,
            Bounds.Width,
            Bounds.Height);

        // 整棵树比视口大得多时（最低适应缩放也放不下），左上角对齐只会让人看到一堆碎方框，
        // 改成锚在根节点上：至少能看出这是棵什么树，再自己折叠或缩放。
        if (!_layout.IsEmpty
            && (_layout.ExtentWidth * _viewport.Scale > Bounds.Width
                || _layout.ExtentHeight * _viewport.Scale > Bounds.Height)
            && _layout.BoundsOf(_layout.RootRowIndex) is { } root)
        {
            _viewport.CenterContent(root.CenterX, root.Y, Bounds.Width, Bounds.Height);
        }

        ZoomChanged?.Invoke(this, EventArgs.Empty);
        InvalidateVisual();
    }

    public void ZoomIn() => ZoomAtCenter(1.15);

    public void ZoomOut() => ZoomAtCenter(1 / 1.15);

    public void ResetZoom()
    {
        _viewport.Reset();
        ZoomChanged?.Invoke(this, EventArgs.Empty);
        InvalidateVisual();
    }

    /// <summary>把某行的方框带回视口（已在视口内则不动，避免点击时画面跳）。</summary>
    public void RevealRow(int rowIndex)
    {
        if (_layout.BoundsOf(rowIndex) is { } box && _viewport.Reveal(box, Bounds.Width, Bounds.Height))
        {
            InvalidateVisual();
        }
    }
}
