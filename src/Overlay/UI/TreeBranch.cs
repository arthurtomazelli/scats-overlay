using System.Windows;
using System.Windows.Media;

namespace Overlay.UI;

/// <summary>
/// The "├─" / "└─" of a row nested under the one above. Drawn rather than typed so the vertical
/// line stays unbroken across the gaps between rows.
/// </summary>
public sealed class TreeBranch : FrameworkElement
{
    private readonly Pen _pen;
    private readonly double _textCentre;
    private bool _last;

    /// <param name="textCentre">Height of the label's middle above the bottom of the row.</param>
    public TreeBranch(Brush brush, double textCentre)
    {
        _pen = new Pen(brush, 1);
        _pen.Freeze();
        _textCentre = textCentre;
        SnapsToDevicePixels = true;
    }

    /// <summary>The last branch stops at its own row.</summary>
    public bool Last
    {
        get => _last;
        set
        {
            if (_last == value) return;
            _last = value;
            InvalidateVisual();
        }
    }

    protected override void OnRender(DrawingContext dc)
    {
        double x = Math.Floor(ActualWidth * 0.25) + 0.5;
        double y = Math.Floor(ActualHeight - _textCentre) + 0.5;
        dc.DrawLine(_pen, new Point(x, 0), new Point(x, _last ? y : ActualHeight));
        dc.DrawLine(_pen, new Point(x, y), new Point(Math.Floor(ActualWidth * 0.75), y));
    }
}
