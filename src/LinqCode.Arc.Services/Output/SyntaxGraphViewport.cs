namespace LinqCode.Arc.Services.Output;

/// <summary>
/// 关系图视口：内容坐标与屏幕坐标互换、适应窗口、以光标为中心缩放、把某个方框带回视口。
/// 纯几何状态，不碰任何控件，便于单测与复用（控件只负责把 <see cref="Scale"/> 画出来）。
/// </summary>
public sealed class SyntaxGraphViewport
{
    public const double MinScale = 0.25;

    /// <summary>适应窗口时最多缩到这里：再小标签只剩几个像素，整棵树看得见也认不出。</summary>
    public const double FitMinScale = 0.6;

    public const double MaxScale = 2.4;

    private const double FitMargin = 20;

    public double Scale { get; private set; } = 1;

    /// <summary>横向平移（屏幕像素）。</summary>
    public double OffsetX { get; private set; }

    /// <summary>纵向平移（屏幕像素）。</summary>
    public double OffsetY { get; private set; }

    /// <summary>用户是否手动改过缩放/平移；没改过时尺寸变化自动重新适应窗口。</summary>
    public bool IsUserAdjusted { get; private set; }

    public double ToContentX(double screenX) => (screenX - OffsetX) / Scale;

    public double ToContentY(double screenY) => (screenY - OffsetY) / Scale;

    public double ToScreenX(double contentX) => (contentX * Scale) + OffsetX;

    public double ToScreenY(double contentY) => (contentY * Scale) + OffsetY;

    public void MarkUserAdjusted() => IsUserAdjusted = true;

    /// <summary>回到 100% 且不平移（用户主动「重置」时用，之后不再自动适应窗口）。</summary>
    public void Reset()
    {
        Scale = 1;
        OffsetX = 0;
        OffsetY = 0;
        IsUserAdjusted = true;
    }

    /// <summary>整图适应视口：横向居中、纵向贴顶，缩放上限 100%，避免小树被放大到模糊。</summary>
    public void Fit(double extentWidth, double extentHeight, double viewportWidth, double viewportHeight)
    {
        IsUserAdjusted = false;
        if (extentWidth <= 0 || extentHeight <= 0 || viewportWidth < FitMargin || viewportHeight < FitMargin)
        {
            return;
        }

        var scaleX = (viewportWidth - FitMargin) / extentWidth;
        var scaleY = (viewportHeight - FitMargin) / extentHeight;
        Scale = Math.Clamp(Math.Min(scaleX, scaleY), FitMinScale, 1.0);

        var contentHeight = extentHeight * Scale;
        OffsetX = Math.Max(0, (viewportWidth - (extentWidth * Scale)) / 2);
        OffsetY = contentHeight + FitMargin <= viewportHeight ? FitMargin / 2 : 0;
    }

    /// <summary>以屏幕点为中心缩放，返回是否真的变了（用于决定要不要重绘）。</summary>
    public bool ZoomAt(double screenX, double screenY, double factor)
    {
        var next = Math.Clamp(Scale * factor, MinScale, MaxScale);
        if (Math.Abs(next - Scale) < 0.0001)
        {
            return false;
        }

        var contentX = ToContentX(screenX);
        var contentY = ToContentY(screenY);
        Scale = next;
        OffsetX = screenX - (contentX * Scale);
        OffsetY = screenY - (contentY * Scale);
        IsUserAdjusted = true;
        return true;
    }

    /// <summary>拖动平移：直接给绝对偏移（调用方按「按下时的偏移 + 位移」算）。</summary>
    public void PanTo(double offsetX, double offsetY)
    {
        OffsetX = offsetX;
        OffsetY = offsetY;
        IsUserAdjusted = true;
    }

    /// <summary>
    /// 把内容里的某个点搬到视口中心，但**不算「用户调过视口」**：窗口尺寸再变时还会重新适应。
    /// </summary>
    /// <remarks>
    /// 整棵树常常比视口大得多（391 个节点按最小缩放也放不下），这时按左上角对齐只能看到最左边的叶子，
    /// 一屏全是碎方框；锚到根节点上至少能看出「这是一棵什么树」。
    /// </remarks>
    public void CenterContent(double contentX, double contentY, double viewportWidth, double viewportHeight)
    {
        IsUserAdjusted = false;
        OffsetX = (viewportWidth / 2) - (contentX * Scale);
        OffsetY = (viewportHeight / 2) - (contentY * Scale);
    }

    /// <summary>方框已在视口内则不动（避免点击时视图跳动），否则居中显示。</summary>
    public bool Reveal(SyntaxGraphBox box, double viewportWidth, double viewportHeight)
    {
        if (viewportWidth <= FitMargin || viewportHeight <= FitMargin)
        {
            return false;
        }

        var left = ToScreenX(box.X);
        var top = ToScreenY(box.Y);
        var right = ToScreenX(box.Right);
        var bottom = ToScreenY(box.Bottom);
        var inside = left >= 8
            && top >= 8
            && right <= viewportWidth - 8
            && bottom <= viewportHeight - 8;
        if (inside)
        {
            return false;
        }

        OffsetX = (viewportWidth / 2) - (box.CenterX * Scale);
        OffsetY = (viewportHeight / 2) - ((box.Y + (box.Height / 2)) * Scale);
        IsUserAdjusted = true;
        return true;
    }
}
