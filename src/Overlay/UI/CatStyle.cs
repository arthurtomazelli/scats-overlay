using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Overlay.Config;

namespace Overlay.UI;

/// <summary>
/// The cat menu's look, taken from the cat's thought bubble: its font, its color, square pixel
/// edges and bracketed words instead of buttons. Refreshed from the config each time the menu opens.
/// </summary>
internal static class CatStyle
{
    /// <summary>The "xp" skin is on: real buttons, boxed lists and a progress bar.</summary>
    public static bool Xp { get; private set; }

    public static FontFamily Font { get; private set; } = new("Consolas");
    public static Brush Ink { get; private set; } = Brushes.White;
    public static Brush Dim { get; private set; } = Brushes.Gray;
    public static Brush Line { get; private set; } = Brushes.Gray;
    /// <summary>Something went wrong, or needs attention.</summary>
    public static Brush Accent { get; private set; } = Brushes.OrangeRed;
    /// <summary>News and things under way: who is sending, progress, what the mouse is on.</summary>
    public static Brush Info { get; private set; } = Brushes.CornflowerBlue;
    /// <summary>It worked.</summary>
    public static Brush Good { get; private set; } = Brushes.LightGreen;
    public static Brush Fill { get; private set; } = Brushes.Black;

    /// <summary>Flash mode: the cat is a dog, and the little silhouette in the XP title bar follows.</summary>
    public static bool Dog { get; private set; }

    /// <summary>With <see cref="Dog"/>: the dog is Zeus, in his own colors.</summary>
    public static bool Zeus { get; private set; }

    public static void Apply(WidgetConfig cfg)
    {
        Dog = cfg.Cat.Dog;
        Zeus = cfg.Cat.Zeus;
        Xp = XpSkin.Is(cfg.Cat);
        if (Xp)
        {
            Font = XpSkin.Font;
            Ink = Brushes.Black;
            Dim = XpSkin.Gray;
            Line = XpSkin.TabEdge;
            Fill = XpSkin.Face;
            Accent = Solid(Color.FromRgb(0xB8, 0x37, 0x1A), 255);
            Info = XpSkin.Blue;
            Good = Solid(Color.FromRgb(0x1E, 0x7A, 0x1E), 255);
            return;
        }
        // The cat's brighter tone when it matches the widget (its softer one is hard to read at this size).
        var tint = CatWindow.TintFor(cfg);
        if (string.Equals(cfg.Cat.Color, "match", StringComparison.OrdinalIgnoreCase))
        {
            try { tint = (Color)ColorConverter.ConvertFromString(cfg.Cat.LightColor); }
            catch (FormatException) { }
        }
        // A dark cat needs a light box behind it to be read.
        bool darkCat = 0.299 * tint.R + 0.587 * tint.G + 0.114 * tint.B < 100;
        Font = new FontFamily(cfg.Cat.BubbleFont);
        Ink = Solid(tint, 235);
        Dim = Solid(tint, 160);
        Line = Solid(tint, 170);
        Fill = Solid(darkCat ? Color.FromRgb(0xF2, 0xF2, 0xF2) : Color.FromRgb(0x10, 0x10, 0x12), 228);
        Color accent;
        try { accent = (Color)ColorConverter.ConvertFromString(cfg.AccentColor); }
        catch (FormatException) { accent = Color.FromRgb(0xFF, 0x7A, 0x59); }
        Accent = Solid(accent, 255);
        // The same soft tone in two hues; deeper on the light box so they stay readable.
        Info = Solid(darkCat ? Color.FromRgb(0x4A, 0x55, 0xC8) : Color.FromRgb(0xB1, 0xB9, 0xF9), 255);
        Good = Solid(darkCat ? Color.FromRgb(0x2E, 0x8B, 0x45) : Color.FromRgb(0xB1, 0xF9, 0xB9), 255);
    }

    public static TextBlock Text(string text, Brush? color = null, double size = 12) => new()
    {
        Text = text, Foreground = color ?? Ink, FontSize = size, TextTrimming = TextTrimming.CharacterEllipsis,
        VerticalAlignment = VerticalAlignment.Center,
    };

    /// <summary>A "[word]" that lights up under the mouse; with the XP skin, a push button.</summary>
    public static FrameworkElement Button(string text, Action click, Brush? color = null)
    {
        if (Xp) return XpSkin.Button(text, click);
        var rest = color ?? Dim;
        var block = Text($"[{text}]", rest);
        block.Background = Brushes.Transparent;
        block.Cursor = Cursors.Hand;
        block.Margin = new Thickness(8, 0, 0, 0);
        block.MouseEnter += (_, _) => block.Foreground = Info;
        block.MouseLeave += (_, _) => block.Foreground = rest;
        block.MouseLeftButtonUp += (_, e) => { e.Handled = true; click(); };
        return block;
    }

    /// <summary>The small "x" that takes an entry off a list.</summary>
    public static FrameworkElement Remove(Action click) => Xp ? XpSkin.Remove(click) : Button("x", click);

    /// <summary>
    /// Where a list's rows go: straight onto the page, or with the XP skin into a white box added to it.
    /// </summary>
    public static Panel List(Panel page)
    {
        if (!Xp) return page;
        var rows = new StackPanel();
        page.Children.Add(XpSkin.Box(rows));
        return rows;
    }

    /// <summary>"title ─────── [action]": a heading with a hairline running to its actions.</summary>
    public static UIElement Section(string title, params (string Text, Action Click)?[] actions)
    {
        var row = new DockPanel { Margin = Xp ? new Thickness(0, 12, 0, 6) : new Thickness(0, 18, 0, 8) };
        var label = Text(title, Xp ? Info : Dim);
        if (Xp) label.FontWeight = FontWeights.Bold;
        DockPanel.SetDock(label, Dock.Left);
        row.Children.Add(label);
        foreach (var action in actions.Reverse())
        {
            if (action is not { } a) continue;
            var button = Button(a.Text, a.Click);
            DockPanel.SetDock(button, Dock.Right);
            row.Children.Add(button);
        }
        row.Children.Add(new Border
        {
            Height = 1, Background = Xp ? XpSkin.Rule : Dim, Opacity = Xp ? 1 : 0.5, Margin = new Thickness(8, 2, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
        });
        return row;
    }

    /// <summary>A row with something kept at its right end and text that gives way to it.</summary>
    public static DockPanel Row(UIElement main, params UIElement[] right)
    {
        var row = new DockPanel();
        // Room between a trimmed name's dots and what sits to its right.
        if (right.Length > 0 && main is FrameworkElement text) text.Margin = new Thickness(0, 0, 8, 0);
        foreach (var element in right.Reverse())
        {
            DockPanel.SetDock(element, Dock.Right);
            row.Children.Add(element);
        }
        row.Children.Add(main);
        return row;
    }

    public static string Bar(double progress)
    {
        const int cells = 18;
        int full = (int)Math.Round(Math.Clamp(progress, 0, 1) * cells);
        return new string('█', full) + new string('░', cells - full) + $" {(int)(progress * 100),3}%";
    }

    /// <summary>A bar of characters with its percentage, or the XP skin's bar of green chunks.</summary>
    public static FrameworkElement Progress(double progress, Brush color) =>
        Xp ? XpSkin.Progress(progress) : Text(Bar(progress), color);

    public static string Size(long bytes) => bytes switch
    {
        >= 1L << 30 => $"{bytes / (double)(1L << 30):0.0} GB",
        >= 1L << 20 => $"{bytes / (double)(1L << 20):0.0} MB",
        >= 1L << 10 => $"{bytes / (double)(1L << 10):0} KB",
        _ => $"{bytes} B",
    };

    private static Brush Solid(Color color, byte alpha)
    {
        var brush = new SolidColorBrush(Color.FromArgb(alpha, color.R, color.G, color.B));
        brush.Freeze();
        return brush;
    }
}

/// <summary>
/// The thought bubble's frame, grown: a box with notched corners and two dots stepping down toward
/// the cat below it.
/// </summary>
internal sealed class PixelBox : Decorator
{
    private const double Edge = 2, Pad = 12;
    /// <summary>Room under the box for its two dots, down to the cat.</summary>
    public const double Tail = 18;

    /// <summary>False for a box that doesn't point at the cat (the settings window).</summary>
    public bool Tailed { get; init; } = true;

    /// <summary>A solid box, for one with a lot to read in it (the settings window).</summary>
    public bool Opaque { get; init; }

    private double Under => Tailed ? Tail : 0;

    protected override Size MeasureOverride(Size constraint)
    {
        var inside = new Size(Math.Max(0, constraint.Width - 2 * Pad), Math.Max(0, constraint.Height - 2 * Pad - Under));
        Child?.Measure(inside);
        var child = Child?.DesiredSize ?? default;
        return new Size(child.Width + 2 * Pad, child.Height + 2 * Pad + Under);
    }

    protected override Size ArrangeOverride(Size size)
    {
        Child?.Arrange(new Rect(Pad, Pad, Math.Max(0, size.Width - 2 * Pad), Math.Max(0, size.Height - 2 * Pad - Under)));
        return size;
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight - Under, t = Edge;
        if (w <= 2 * t || h <= 2 * t) return;
        var fill = Opaque && CatStyle.Fill is SolidColorBrush s ? new SolidColorBrush(Color.FromRgb(s.Color.R, s.Color.G, s.Color.B)) : CatStyle.Fill;
        dc.DrawRectangle(fill, null, new Rect(t, t, w - 2 * t, h - 2 * t));
        dc.DrawRectangle(CatStyle.Line, null, new Rect(t, 0, w - 2 * t, t));
        dc.DrawRectangle(CatStyle.Line, null, new Rect(t, h - t, w - 2 * t, t));
        dc.DrawRectangle(CatStyle.Line, null, new Rect(0, t, t, h - 2 * t));
        dc.DrawRectangle(CatStyle.Line, null, new Rect(w - t, t, t, h - 2 * t));
        if (!Tailed) return;
        double middle = Math.Floor(w / 2);
        dc.DrawRectangle(CatStyle.Line, null, new Rect(middle, h + 4, 6, 6));
        dc.DrawRectangle(CatStyle.Line, null, new Rect(middle - 5, h + 13, 4, 4));
    }
}
