using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using LinqCode.Arc.Localization;
using LinqCode.Arc.Services.Output;

namespace LinqCode.Arc.Controls;

public sealed partial class SyntaxGraphView : Control
{
    // 绘制：连线 → 盒子 → 折叠标记 → 空态文字。Render 是唯一入口，其余都是它的分工。
    public override void Render(DrawingContext context)
    {
        var palette = _palette ??= SyntaxGraphPalette.Resolve(this);
        var size = Bounds.Size;
        context.FillRectangle(palette.Background, new Rect(size));

        if (_layout.IsEmpty)
        {
            DrawCentered(
                context,
                palette.MutedText,
                ArcLocalizationHub.Current?["Results.Syntax.Graph.Empty"] ?? EmptyTextFallback,
                size);
            return;
        }

        using (context.PushClip(new Rect(size)))
        using (context.PushTransform(new Matrix(
            _viewport.Scale,
            0,
            0,
            _viewport.Scale,
            _viewport.OffsetX,
            _viewport.OffsetY)))
        {
            DrawConnectors(context, palette);
            DrawBoxes(context, palette);
        }
    }

    /// <summary>父子连线 + 指向子节点的箭头：一次遍历画完，不必为每条线单独建图元。</summary>
    private void DrawConnectors(DrawingContext context, SyntaxGraphPalette palette)
    {
        var pen = PenFor(palette.Edge, 1);
        var arrows = new StreamGeometry();
        using (var arrow = arrows.Open())
        {
            foreach (var edge in _layout.Edges)
            {
                var elbowY = edge.ElbowY;
                context.DrawLine(pen, new Point(edge.StartX, edge.StartY), new Point(edge.StartX, elbowY));
                context.DrawLine(pen, new Point(edge.StartX, elbowY), new Point(edge.EndX, elbowY));
                context.DrawLine(pen, new Point(edge.EndX, elbowY), new Point(edge.EndX, edge.EndY));

                arrow.BeginFigure(
                    new Point(edge.EndX - ArrowHalfWidth, edge.EndY - ArrowHeight),
                    isFilled: true);
                arrow.LineTo(new Point(edge.EndX + ArrowHalfWidth, edge.EndY - ArrowHeight));
                arrow.LineTo(new Point(edge.EndX, edge.EndY));
                arrow.EndFigure(true);
            }
        }

        context.DrawGeometry(palette.Edge, null, arrows);
    }

    private void DrawBoxes(DrawingContext context, SyntaxGraphPalette palette)
    {
        foreach (var box in _layout.Boxes)
        {
            var role = box.Node.Role;
            var isSelected = box.Node.RowIndex == SelectedRowIndex;
            var isHover = box.Node.RowIndex == _hoverRow;
            var border = isSelected || isHover ? palette.Selection : palette.BorderOf(role);
            var pen = PenFor(border, isSelected ? 1.8 : isHover ? 1.3 : 1.0);
            context.DrawRectangle(
                palette.FillOf(role),
                pen,
                new Rect(box.X, box.Y, box.Width, box.Height),
                BoxRadius,
                BoxRadius);

            var label = Label(box.Node.Label, palette.TextOf(role));
            // 折叠的节点右侧要留出小三角的位置，否则文字会压到三角上。
            var reserved = box.Node.HasChildren && !box.Node.IsExpanded ? 18 : 8;
            label.MaxTextWidth = Math.Max(8, box.Width - reserved);
            // 只给宽度约束的话，多出来的字会折到第二行、跑到 20 高的方框外面（截图里方框右下角
            // 那个孤零零的字符就是它）。给高度约束 + 裁剪双保险：前者让排版只出一行，
            // 后者兜住高 DPI 下行高变大、一行都放不下的情况。
            label.MaxTextHeight = box.Height + 6;
            label.Trimming = TextTrimming.CharacterEllipsis;
            using (context.PushClip(new Rect(box.X + 3, box.Y, Math.Max(1, box.Width - 6), box.Height)))
            {
                context.DrawText(label, new Point(box.X + 5, box.Y + ((box.Height - label.Height) / 2)));
            }

            if (box.Node.HasChildren && !box.Node.IsExpanded)
            {
                DrawCollapsedMark(context, box, border);
            }
        }
    }

    /// <summary>折叠节点右侧的小三角：提示「还有子项未展开」。</summary>
    private static void DrawCollapsedMark(DrawingContext context, SyntaxGraphBox box, IBrush brush)
    {
        var centerY = box.Y + (box.Height / 2);
        var right = box.Right - 6;
        // 三角形只有一种形状、位置每帧都变：基准几何建一次，绘制时平移。原来的写法每帧
        // 新建 StreamGeometry + 三条线段，391 个折叠节点就是 391 个临时图元。
        using (context.PushTransform(Matrix.CreateTranslation(right - 3, centerY - 2.4)))
        {
            context.DrawGeometry(brush, null, CollapsedMarkGeometry);
        }
    }

    private static StreamGeometry CreateCollapsedMarkGeometry()
    {
        var mark = new StreamGeometry();
        using (var figure = mark.Open())
        {
            figure.BeginFigure(new Point(0, 0), isFilled: true);
            figure.LineTo(new Point(6, 0));
            figure.LineTo(new Point(3, 5));
            figure.EndFigure(true);
        }

        return mark;
    }

    private static void DrawCentered(DrawingContext context, IBrush brush, string text, Size viewport)
    {
        var formatted = new FormattedText(
            text,
            System.Globalization.CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight,
            Typeface.Default,
            12,
            brush);
        context.DrawText(
            formatted,
            new Point(
                Math.Max(12, (viewport.Width - formatted.Width) / 2),
                Math.Max(12, (viewport.Height - formatted.Height) / 2)));
    }
}
