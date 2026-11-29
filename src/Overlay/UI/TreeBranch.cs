using System.Windows;
using System.Windows.Media;

namespace Overlay.UI;

/// <summary>
/// The "├─" / "└─" of a nested row. Drawn rather than typed so the vertical lines stay unbroken
/// across the gaps between rows.
/// </summary>
public sealed class TreeBranch : FrameworkElement
{
    private readonly Pen _pen;
    private readonly double _textCentre;
    private (double Indent, int Depth, bool Last, bool OuterLine) _shape;

    /// <param name="textCentre">Height of the label's middle above the bottom of the row.</param>
    public TreeBranch(Brush brush, double textCentre)
    {
        _pen = new Pen(brush, 1);
        _pen.Freeze();
        _textCentre = textCentre;
        SnapsToDevicePixels = true;
    }

    /// <param name="indent">Width of one nesting level.</param>
    /// <param name="last">The last branch at its level stops at its own row.</param>
    /// <param name="outerLine">At depth 2, also draw the first level's line straight through.</param>
    public void Shape(double indent, int depth, bool last, bool outerLine)
    {
        var shape = (indent, depth, last, outerLine);
        if (_shape == shape) return;
        _shape = shape;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        var (indent, depth, last, outerLine) = _shape;
        if (depth < 1) return;

        double LineX(int level) => Math.Floor(indent * (level + 0.25)) + 0.5;
        double x = LineX(depth - 1);
        double y = Math.Floor(ActualHeight - _textCentre) + 0.5;

        dc.DrawLine(_pen, new Point(x, 0), new Point(x, last ? y : ActualHeight));
        dc.DrawLine(_pen, new Point(x, y), new Point(Math.Floor(x + indent * 0.5), y));
        if (depth > 1 && outerLine)
            dc.DrawLine(_pen, new Point(LineX(0), 0), new Point(LineX(0), ActualHeight));
    }
}
