using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Overlay.Config;

namespace Overlay.UI;

/// <summary>
/// The "xp" skin: a Windows XP style window, buttons, tabs, lists and progress bar, and the yellow
/// of its tooltips. Everything is drawn here; no images, icons or fonts come with it.
/// </summary>
internal static class XpSkin
{
    /// <summary>From a list box's outer edge to its content: border plus padding.</summary>
    public const double Inset = 7;
    public const double RowHeight = 23;
    private const double ButtonHeight = 21;

    public static bool Is(CatConfig cfg) => string.Equals(cfg.Skin, "xp", StringComparison.OrdinalIgnoreCase);

    public static readonly FontFamily Font = new("Tahoma");
    private static readonly FontFamily TitleFont = new("Trebuchet MS, Tahoma");

    public static readonly Brush Face = Solid("#ECE9D8");
    public static readonly Brush Gray = Solid("#6D6B5C");
    public static readonly Brush Blue = Solid("#0046D5");
    public static readonly Brush Tooltip = Solid("#FFFFE1");
    public static readonly Brush TabEdge = Solid("#919B9C");
    public static readonly Brush Rule = Gradient(0, ("#D0D0BF", 0), ("#00D0D0BF", 1));
    private static readonly Brush Page = Solid("#FCFCFE");
    private static readonly Brush Selection = Solid("#316AC5");
    private static readonly Brush ListEdge = Solid("#7F9DB9");
    private static readonly Brush BarEdge = Solid("#686868");
    private static readonly Brush FrameBlue = Solid("#B9D0F0");
    private static readonly Brush FrameEdge = Solid("#1C2B4A");
    private static readonly Brush TitleBar = Gradient(90, ("#0997FF", 0), ("#0053EE", .08), ("#0050EE", .4),
        ("#0066FF", .88), ("#0066FF", .93), ("#005BFF", .95), ("#003DD7", .96), ("#003DD7", 1));
    private static readonly Brush ButtonFace = Gradient(90, ("#FFFFFF", 0), ("#ECEBE5", .85), ("#D6D0C5", 1));
    private static readonly Brush ButtonDown = Gradient(90, ("#D6D0C5", 0), ("#ECEBE5", 1));
    private static readonly Brush ButtonEdge = Solid("#003C74");
    private static readonly Brush ButtonGlow = Solid("#FAC15A");
    private static readonly Brush Red = Gradient(60, ("#E9A08C", 0), ("#D2512E", .45), ("#B8371A", 1));
    private static readonly Brush Chunk = Gradient(90, ("#ACF5A8", 0), ("#2EC52A", .5), ("#8FE88B", 1));

    /// <summary>The whole popup: blue title bar with its red close button, and the beige dialog under it.</summary>
    public static FrameworkElement Window(TextBlock caption, Action close, UIElement tabs, UIElement page,
        Action? drag = null, bool tail = true)
    {
        var bar = new DockPanel { Margin = new Thickness(8, 0, 5, 0) };
        var x = CloseBox(21, 9, close);
        DockPanel.SetDock(x, Dock.Right);
        bar.Children.Add(x);
        var icon = CatIcon();
        DockPanel.SetDock(icon, Dock.Left);
        bar.Children.Add(icon);
        bar.Children.Add(caption);

        var tabLine = new Border
        {
            BorderBrush = TabEdge, BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(2, 0, 0, 0), Child = tabs,
        };
        var body = new DockPanel();
        DockPanel.SetDock(tabLine, Dock.Top);
        body.Children.Add(tabLine);
        body.Children.Add(new Border
        {
            Background = Page, BorderBrush = TabEdge, BorderThickness = new Thickness(1, 0, 1, 1),
            Padding = new Thickness(10), Child = page,
        });

        var window = new DockPanel();
        var title = new Border { Height = 30, Background = TitleBar, CornerRadius = new CornerRadius(6, 6, 0, 0), Child = bar };
        if (drag is not null) title.MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed) drag(); };
        DockPanel.SetDock(title, Dock.Top);
        window.Children.Add(title);
        window.Children.Add(new Border
        {
            Margin = new Thickness(4, 0, 4, 4), Background = Face, Padding = new Thickness(6, 6, 6, 8), Child = body,
        });
        return new Border
        {
            Background = FrameBlue, BorderBrush = FrameEdge, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(7, 7, 0, 0), Child = window,
            // As far above the cat as the default skin's box.
            Margin = new Thickness(0, 0, 0, tail ? PixelBox.Tail : 0),
        };
    }

    public static TextBlock Caption() => new()
    {
        FontFamily = TitleFont, FontWeight = FontWeights.Bold, FontSize = 13, Foreground = Brushes.White,
        VerticalAlignment = VerticalAlignment.Center,
    };

    /// <summary>A little white cat's head for the title bar (no eyes); flash mode gets the dog's, all white, with eyes.</summary>
    private static UIElement CatIcon() => CatStyle.Dog ? DogIcon() : new Path
    {
        Data = Geometry.Parse("M0,0 L4,4 L10,4 L14,0 L14,11 Q14,14 11,14 L3,14 Q0,14 0,11 Z"),
        Fill = Brushes.White, Margin = new Thickness(0, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center,
    };

    /// <summary>
    /// The dog's head, cell for cell from its sitting sprite: all white, with eyes and the one-cell neck between ear and body. A tiny bitmap
    /// scaled by whole pixels, so the edges stay crisp (blocks of fractional size smear).
    /// </summary>
    private static UIElement DogIcon()
    {
        const int rows = 7, first = 1, last = 11, cell = 2;
        var sprite = CatStyle.Zeus ? DogSprites.Zeus(DogSprites.Sitting) : DogSprites.Sitting;
        int w = last - first + 1;
        var pixels = new byte[w * rows * 4];
        for (int y = 0; y < rows; y++)
            for (int x = 0; x < w; x++)
            {
                char c = sprite[y][x + first];
                if (c == '.' || c == 'n') continue; // the gap under each ear stays (the neck); the nose is cut out
                int i = (y * w + x) * 4;
                // BGRA: eyes dark blue, ears tan, the rest white.
                (pixels[i], pixels[i + 1], pixels[i + 2]) = c switch
                {
                    'e' => ((byte)215, (byte)61, (byte)0),
                    'x' => CatStyle.Zeus ? ((byte)36, (byte)29, (byte)30) : ((byte)151, (byte)187, (byte)205), // Zeus's ears are dark
                    // Zeus: dark head and eyes, the grey ring and white goatee (BGRA).
                    'E' => ((byte)14, (byte)10, (byte)10),
                    'h' => ((byte)64, (byte)56, (byte)58),
                    'g' or 'm' => ((byte)178, (byte)174, (byte)176),
                    'G' => ((byte)124, (byte)116, (byte)118),
                    _ => ((byte)255, (byte)255, (byte)255),
                };
                pixels[i + 3] = 255;
            }
        var bitmap = BitmapSource.Create(w, rows, 96, 96, PixelFormats.Bgra32, null, pixels, w * 4);
        bitmap.Freeze();
        var image = new Image
        {
            Source = bitmap, Width = w * cell, Height = rows * cell, Stretch = Stretch.Fill,
            SnapsToDevicePixels = true, Margin = new Thickness(0, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center,
        };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.NearestNeighbor);
        return image;
    }

    public static FrameworkElement Tab(string title, bool chosen, Action click)
    {
        var inside = new StackPanel();
        inside.Children.Add(new Border { Height = 2, Background = chosen ? ButtonGlow : Brushes.Transparent });
        inside.Children.Add(new TextBlock { Text = title, Foreground = Brushes.Black, Margin = new Thickness(12, 2, 12, 4) });
        var tab = new Border
        {
            Background = chosen ? Page : ButtonFace, BorderBrush = TabEdge, BorderThickness = new Thickness(1, 1, 1, 0),
            CornerRadius = new CornerRadius(3, 3, 0, 0), Cursor = Cursors.Hand,
            // The chosen one stands over the line under the tabs.
            Margin = new Thickness(0, chosen ? 0 : 2, 0, chosen ? -1 : 0),
            Child = inside,
        };
        tab.MouseLeftButtonUp += (_, e) => { e.Handled = true; click(); };
        return tab;
    }

    public static FrameworkElement Button(string text, Action click, double minWidth = 64)
    {
        var inner = new Border
        {
            BorderThickness = new Thickness(1), BorderBrush = Brushes.Transparent, CornerRadius = new CornerRadius(2),
            Child = new TextBlock
            {
                Text = text, Foreground = Brushes.Black, FontSize = 11, Margin = new Thickness(7, 0, 7, 1),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            },
        };
        // One size for all, so columns of buttons line up.
        var button = new Border
        {
            MinWidth = minWidth, Height = ButtonHeight, Margin = new Thickness(6, 0, 0, 0), Background = ButtonFace,
            BorderBrush = ButtonEdge, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(3),
            VerticalAlignment = VerticalAlignment.Center, Cursor = Cursors.Hand, Child = inner,
        };
        button.MouseEnter += (_, _) => inner.BorderBrush = ButtonGlow;
        button.MouseLeave += (_, _) => { inner.BorderBrush = Brushes.Transparent; button.Background = ButtonFace; };
        button.MouseLeftButtonDown += (_, e) => { e.Handled = true; button.Background = ButtonDown; };
        button.MouseLeftButtonUp += (_, e) => { e.Handled = true; button.Background = ButtonFace; click(); };
        return button;
    }

    public static FrameworkElement Remove(Action click) => CloseBox(16, 7, click);

    /// <summary>The red square with a white cross.</summary>
    private static FrameworkElement CloseBox(double size, double cross, Action click)
    {
        var box = new Border
        {
            Width = size, Height = size, Background = Red, BorderBrush = Brushes.White, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(3), Cursor = Cursors.Hand, VerticalAlignment = VerticalAlignment.Center,
            Child = new Path
            {
                Data = Geometry.Parse("M0,0 L1,1 M1,0 L0,1"), Stretch = Stretch.Fill, Width = cross, Height = cross,
                Stroke = Brushes.White, StrokeThickness = 1.8,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            },
        };
        box.MouseEnter += (_, _) => box.Opacity = 0.85;
        box.MouseLeave += (_, _) => box.Opacity = 1;
        box.MouseLeftButtonDown += (_, e) => e.Handled = true;
        box.MouseLeftButtonUp += (_, e) => { e.Handled = true; click(); };
        return box;
    }

    /// <summary>The white, thin-edged box lists sit in.</summary>
    public static Border Box(UIElement content) => new()
    {
        Background = Brushes.White, BorderBrush = ListEdge, BorderThickness = new Thickness(1),
        Padding = new Thickness(Inset - 1, 3, Inset - 1, 3), Child = content,
    };

    /// <summary>
    /// A box for rows that light up: they span it and keep their own side room, so the bar isn't cut
    /// off by whatever scrolls them. Their words still line up with those in other boxes.
    /// </summary>
    public static Border SelectionBox(UIElement content)
    {
        var box = Box(content);
        box.Padding = new Thickness(1, 3, 1, 3);
        return box;
    }

    /// <summary>The selection bar under the mouse, its words in white.</summary>
    public static void Highlight(Border row, IReadOnlyList<TextBlock> words)
    {
        var rest = words.Select(w => w.Foreground).ToList();
        row.Padding = new Thickness(Inset - 2, 0, Inset - 2, 0);
        row.MouseEnter += (_, _) =>
        {
            row.Background = Selection;
            foreach (var word in words) word.Foreground = Brushes.White;
        };
        row.MouseLeave += (_, _) =>
        {
            row.Background = Brushes.Transparent;
            for (int i = 0; i < words.Count; i++) words[i].Foreground = rest[i];
        };
    }

    public static FrameworkElement Progress(double progress) => new Border
    {
        Background = Brushes.White, BorderBrush = BarEdge, BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(3), Padding = new Thickness(2), Height = 15, Margin = new Thickness(0, 2, 0, 0),
        Child = new Chunks(Math.Clamp(progress, 0, 1)),
    };

    private sealed class Chunks(double progress) : FrameworkElement
    {
        protected override void OnRender(DrawingContext dc)
        {
            const double wide = 8, gap = 2;
            double filled = ActualWidth * progress;
            for (double x = 0; x < filled; x += wide + gap)
                dc.DrawRectangle(Chunk, null, new Rect(x, 0, Math.Max(0, Math.Min(wide, ActualWidth - x)), ActualHeight));
        }
    }

    private static Brush Solid(string color)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
        brush.Freeze();
        return brush;
    }

    private static Brush Gradient(double angle, params (string Color, double At)[] stops)
    {
        var all = stops.Select(s => new GradientStop((Color)ColorConverter.ConvertFromString(s.Color), s.At));
        var brush = new LinearGradientBrush(new GradientStopCollection(all), angle);
        brush.Freeze();
        return brush;
    }
}
