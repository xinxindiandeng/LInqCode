using System.Windows;
using System.Windows.Media;

namespace LinqCode.UI.Results;

/// <summary>
/// 关系图视口：内容坐标与屏幕坐标互换、适应窗口、以光标为中心缩放、把某个方框带回视口。
/// 纯几何状态，不碰任何控件，便于单测与复用。
/// </summary>
public sealed class SyntaxGraphViewport
{
    public const double MinScale = 0.25;
    public const double MaxScale = 2.4;

    private const double FitMargin = 20;

    public double Scale { get; private set; } = 1;

    public Vector Offset { get; private set; }

    /// <summary>用户是否手动改过缩放/平移；没改过时尺寸变化自动重新适应窗口。</summary>
    public bool IsUserAdjusted { get; private set; }

    public MatrixTransform Transform => new(Scale, 0, 0, Scale, Offset.X, Offset.Y);

    public Point ToContent(Point screen) =>
        new((screen.X - Offset.X) / Scale, (screen.Y - Offset.Y) / Scale);

    public Point ToScreen(Point content) =>
        new((content.X * Scale) + Offset.X, (content.Y * Scale) + Offset.Y);

    public void MarkUserAdjusted() => IsUserAdjusted = true;

    public void Reset()
    {
        Scale = 1;
        Offset = default;
        IsUserAdjusted = true;
    }

    /// <summary>整图适应视口：横向居中、纵向贴顶，缩放上限 100%，避免小树被放大到模糊。</summary>
    public void Fit(Size extent, Size viewport)
    {
        IsUserAdjusted = false;
        if (extent.Width <= 0 || extent.Height <= 0 || viewport.Width < FitMargin || viewport.Height < FitMargin)
        {
            return;
        }

        var scaleX = (viewport.Width - FitMargin) / extent.Width;
        var scaleY = (viewport.Height - FitMargin) / extent.Height;
        Scale = Math.Clamp(Math.Min(scaleX, scaleY), MinScale, 1.0);

        var contentHeight = extent.Height * Scale;
        Offset = new Vector(
            Math.Max(0, (viewport.Width - (extent.Width * Scale)) / 2),
            contentHeight + FitMargin <= viewport.Height ? FitMargin / 2 : 0);
    }

    /// <summary>以屏幕点为中心缩放，返回是否真的变了（用于决定要不要重绘）。</summary>
    public bool ZoomAt(Point screen, double factor)
    {
        var next = Math.Clamp(Scale * factor, MinScale, MaxScale);
        if (Math.Abs(next - Scale) < 0.0001)
        {
            return false;
        }

        var content = ToContent(screen);
        Scale = next;
        Offset = new Vector(screen.X - (content.X * Scale), screen.Y - (content.Y * Scale));
        IsUserAdjusted = true;
        return true;
    }

    public void PanTo(Vector offset)
    {
        Offset = offset;
        IsUserAdjusted = true;
    }

    /// <summary>方框已在视口内则不动（避免点击时视图跳动），否则居中显示。</summary>
    public bool Reveal(Rect content, Size viewport)
    {
        if (content.IsEmpty || viewport.Width <= FitMargin || viewport.Height <= FitMargin)
        {
            return false;
        }

        var topLeft = ToScreen(content.TopLeft);
        var bottomRight = ToScreen(content.BottomRight);
        var inside = topLeft.X >= 8
            && topLeft.Y >= 8
            && bottomRight.X <= viewport.Width - 8
            && bottomRight.Y <= viewport.Height - 8;
        if (inside)
        {
            return false;
        }

        Offset = new Vector(
            (viewport.Width / 2) - ((content.X + (content.Width / 2)) * Scale),
            (viewport.Height / 2) - ((content.Y + (content.Height / 2)) * Scale));
        IsUserAdjusted = true;
        return true;
    }
}
