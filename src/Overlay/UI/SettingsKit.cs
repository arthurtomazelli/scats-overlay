using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Overlay.UI;

/// <summary>
/// The controls of the settings window, drawn in the cat menu's two looks: the terminal one (bracketed
/// words, pixel lines, the cat's font and color) and the Windows XP one. Each control reports its
/// change through <paramref name="changed"/> after calling its own setter. Read the skin when a
/// control is made, so the window is rebuilt when the skin changes.
/// </summary>
internal sealed class Kit(Window owner, Action changed)
{
    private static bool Xp => CatStyle.Xp;
    private static Brush Ink => CatStyle.Ink;
    private static Brush Dim => CatStyle.Dim;
    private static Brush Line => CatStyle.Line;
    private static Brush Info => CatStyle.Info;

    // XP bits that XpSkin keeps private.
    private static readonly Brush XpEdge = Frozen("#1C5180");
    private static readonly Brush XpGreen = Frozen("#21A121");
    private static readonly Brush XpGroove = Frozen("#ACA899");
    private static readonly Brush XpThumbEdge = Frozen("#6D7F99");
    private static readonly Brush XpSelection = Frozen("#316AC5");
    private static readonly Brush XpThumb = Gradient(("#FFFFFF", 0), ("#ECEBE5", .8), ("#D6D0C5", 1));

    /// <summary>Terminal skin: first letter lower-case, like the cat's own menu (acronyms stay as they are).</summary>
    public static string Case(string s) =>
        Xp || s.Length == 0 || (s.Length > 1 && char.IsUpper(s[1])) || !char.IsUpper(s[0]) ? s : char.ToLowerInvariant(s[0]) + s[1..];

    private static string Cap(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];

    // --- text -------------------------------------------------------------------------------

    private static TextBlock Wrapped(string text, Brush color, double size)
    {
        var t = CatStyle.Text(text, color, size);
        t.TextWrapping = TextWrapping.Wrap;
        t.TextTrimming = TextTrimming.None;
        return t;
    }

    /// <summary>Where a hint under a switch starts, to line up with the switch's words.</summary>
    public static double ToggleIndent => Xp ? 21 : 31;

    /// <summary>Where a hint under a row starts, to line up with the row's control.</summary>
    public const double RowIndent = 170;

    public TextBlock Hint(string text, double indent = 0)
    {
        var t = Wrapped(Case(text), Dim, 11);
        t.Margin = new Thickness(indent, 0, 0, 8);
        return t;
    }

    public UIElement Section(string title, bool first = false)
    {
        var s = (FrameworkElement)CatStyle.Section(Xp ? Cap(title) : title);
        if (first) s.Margin = new Thickness(0, 2, 0, s.Margin.Bottom);
        return s;
    }

    public Grid Row(string label, UIElement control, double labelWidth = 170)
    {
        var grid = new Grid { Margin = new Thickness(0, 4, 0, 4) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(labelWidth) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        var text = Wrapped(Case(label), Ink, 12);
        text.VerticalAlignment = VerticalAlignment.Center;
        text.Margin = new Thickness(0, 0, 8, 0);
        grid.Children.Add(text);
        Grid.SetColumn(control, 1);
        grid.Children.Add(control);
        return grid;
    }

    // --- switches and buttons ---------------------------------------------------------------

    public FrameworkElement Toggle(string text, bool value, Action<bool> set, double margin = 4)
    {
        bool on = value;
        FrameworkElement box;
        Action paint;
        if (Xp)
        {
            var tick = new Path
            {
                Data = Geometry.Parse("M2,5 L4.5,8 L9,2"), Stroke = XpGreen, StrokeThickness = 2,
                StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
            };
            box = new Border
            {
                Width = 13, Height = 13, Background = Brushes.White, BorderBrush = XpEdge, BorderThickness = new Thickness(1),
                VerticalAlignment = VerticalAlignment.Center, Child = tick,
            };
            paint = () => tick.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        }
        else
        {
            var mark = CatStyle.Text("[ ]", Dim, 12);
            box = mark;
            paint = () =>
            {
                mark.Text = on ? "[x]" : "[ ]";
                mark.Foreground = on ? Ink : Dim;
            };
        }
        paint();
        box.Margin = new Thickness(0, 0, 8, 0);

        var label = Wrapped(Case(text), Ink, 12);
        label.VerticalAlignment = VerticalAlignment.Center;
        var row = new DockPanel
        {
            Background = Brushes.Transparent, Cursor = Cursors.Hand, Margin = new Thickness(0, margin, 0, margin),
            HorizontalAlignment = HorizontalAlignment.Left, // only its own words toggle it, not the empty space beside
        };
        DockPanel.SetDock(box, Dock.Left);
        row.Children.Add(box);
        row.Children.Add(label);
        if (!Xp)
        {
            row.MouseEnter += (_, _) => ((TextBlock)box).Foreground = Info;
            row.MouseLeave += (_, _) => paint();
        }
        row.MouseLeftButtonUp += (_, _) =>
        {
            on = !on;
            paint();
            set(on);
            changed();
        };
        return row;
    }

    public FrameworkElement Button(string text, Action click) => CatStyle.Button(Case(text), click, Xp ? null : Ink);

    /// <summary>A small ▲ / ▼ that moves a row; dimmed and dead when it can't.</summary>
    public FrameworkElement Arrow(string glyph, bool enabled, Action click)
    {
        if (Xp)
        {
            var b = XpSkin.Button(glyph, click, 22);
            b.Margin = new Thickness(4, 0, 0, 0);
            b.Opacity = enabled ? 1 : 0.4;
            b.IsHitTestVisible = enabled;
            return b;
        }
        var t = CatStyle.Text(glyph, enabled ? Ink : Dim, 12);
        t.Margin = new Thickness(12, 0, 0, 0);
        t.Opacity = enabled ? 1 : 0.35;
        t.Background = Brushes.Transparent;
        if (enabled)
        {
            t.Cursor = Cursors.Hand;
            t.MouseEnter += (_, _) => t.Foreground = Info;
            t.MouseLeave += (_, _) => t.Foreground = Ink;
            t.MouseLeftButtonUp += (_, e) => { e.Handled = true; click(); };
        }
        return t;
    }

    // --- text boxes -------------------------------------------------------------------------

    private static readonly ControlTemplate BoxTemplate = MakeBoxTemplate();

    /// <summary>Just the text and the caret: the frame around it is ours.</summary>
    private static ControlTemplate MakeBoxTemplate()
    {
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
        border.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
        var host = new FrameworkElementFactory(typeof(ScrollViewer)) { Name = "PART_ContentHost" };
        host.SetValue(UIElement.FocusableProperty, false);
        border.AppendChild(host);
        return new ControlTemplate(typeof(TextBox)) { VisualTree = border };
    }

    private static void StyleBox(TextBox box)
    {
        box.Template = BoxTemplate;
        box.Background = Brushes.Transparent;
        box.BorderThickness = new Thickness(0);
        box.Foreground = Ink;
        box.CaretBrush = Ink;
        box.FontFamily = CatStyle.Font;
        box.FontSize = 12;
        box.Padding = new Thickness(5, 2, 5, 2);
        box.VerticalContentAlignment = VerticalAlignment.Center;
        box.SelectionBrush = Info;
        box.SelectionOpacity = 0.6;
        box.SelectionTextBrush = Xp ? Brushes.White : CatStyle.Fill;
        SpellCheck.SetIsEnabled(box, false);
    }

    /// <summary>The thin frame a field or a list sits in.</summary>
    private static Border Frame(UIElement inside)
    {
        if (!Xp) return new Border { BorderBrush = Line, BorderThickness = new Thickness(1), Child = inside };
        var box = XpSkin.Box(inside);
        box.Padding = new Thickness(1);
        return box;
    }

    /// <summary>A text field; <paramref name="width"/> 0 stretches it.</summary>
    public (Border Frame, TextBox Box) Field(string text, double width = 0)
    {
        var box = new TextBox { Text = text };
        StyleBox(box);
        var frame = Frame(box);
        frame.HorizontalAlignment = width > 0 ? HorizontalAlignment.Left : HorizontalAlignment.Stretch;
        if (width > 0) frame.Width = width;
        return (frame, box);
    }

    public FrameworkElement Text(string value, Action<string> set, double width = 0)
    {
        var (frame, box) = Field(value, width);
        box.TextChanged += (_, _) => { set(box.Text.Trim()); changed(); };
        return frame;
    }

    public FrameworkElement Integer(int value, Action<int> set, double width = 90)
    {
        var (frame, box) = Field(value.ToString(CultureInfo.InvariantCulture), width);
        box.TextChanged += (_, _) =>
        {
            bool ok = int.TryParse(box.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v);
            box.Foreground = ok ? Ink : CatStyle.Accent;
            if (!ok) return;
            set(v);
            changed();
        };
        return frame;
    }

    public FrameworkElement Decimal(double value, Action<double> set, double width = 90)
    {
        var (frame, box) = Field(value.ToString(CultureInfo.CurrentCulture), width);
        box.TextChanged += (_, _) =>
        {
            var text = box.Text.Trim();
            bool ok = double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out double v)
                      || double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out v);
            box.Foreground = ok ? Ink : CatStyle.Accent;
            if (!ok) return;
            set(v);
            changed();
        };
        return frame;
    }

    /// <summary>A "min to max" pair of whole numbers, saved as [min, max].</summary>
    public FrameworkElement Range(List<double> value, Action<List<double>> set)
    {
        int min = (int)(value.Count > 0 ? value[0] : 0), max = (int)(value.Count > 1 ? value[1] : min);
        var panel = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left };
        var from = Integer(min, v => { min = v; set([min, max]); }, 60);
        var to = Integer(max, v => { max = v; set([min, max]); }, 60);
        var word = CatStyle.Text(Xp ? "to" : "to", Dim, 12);
        word.Margin = new Thickness(10, 0, 10, 0);
        panel.Children.Add(from);
        panel.Children.Add(word);
        panel.Children.Add(to);
        return panel;
    }

    // --- choices ----------------------------------------------------------------------------

    /// <summary>
    /// A value picked from a list that drops down. With <paramref name="editable"/> the value can also
    /// be typed (a font, a list of monitors); otherwise it is one of the items.
    /// </summary>
    public FrameworkElement Dropdown(IEnumerable<string> items, string value, Action<string> set, bool editable = false, double width = 210)
    {
        var list = items.ToList();
        var match = list.FirstOrDefault(i => string.Equals(i, value, StringComparison.OrdinalIgnoreCase));
        if (match is null && !editable) list.Add(match = value); // keep a hand-written value selectable
        var current = match ?? value;

        TextBox? edit = null;
        TextBlock? shown = null;
        FrameworkElement text;
        if (editable)
        {
            edit = new TextBox { Text = value };
            StyleBox(edit);
            text = edit;
        }
        else
        {
            shown = CatStyle.Text(current, Ink, 12);
            shown.Margin = new Thickness(6, 3, 6, 3);
            text = shown;
        }

        var arrow = CatStyle.Text("▾", Xp ? CatStyle.Info : Ink, 12);
        arrow.Margin = new Thickness(6, 0, 7, 1);
        arrow.Background = Brushes.Transparent;
        arrow.Cursor = Cursors.Hand;
        var inner = new DockPanel { Background = Brushes.Transparent };
        DockPanel.SetDock(arrow, Dock.Right);
        inner.Children.Add(arrow);
        inner.Children.Add(text);
        var frame = Frame(inner);
        frame.Width = width;
        frame.HorizontalAlignment = HorizontalAlignment.Left;

        var last = value;
        if (edit is not null)
        {
            edit.TextChanged += (_, _) =>
            {
                var typed = edit.Text.Trim();
                if (typed.Length == 0 || typed == last) return;
                last = typed;
                set(typed);
                changed();
            };
        }

        Popup? popup = null;
        void Open()
        {
            if (popup is { IsOpen: true }) return;
            var stack = new StackPanel();
            foreach (var item in list)
            {
                string name = item;
                var row = CatStyle.Text(name, Ink, 12);
                row.Padding = new Thickness(8, 3, 8, 3);
                row.Background = Brushes.Transparent;
                row.Cursor = Cursors.Hand;
                row.TextTrimming = TextTrimming.None;
                bool chosen = string.Equals(name, edit?.Text.Trim() ?? current, StringComparison.OrdinalIgnoreCase);
                if (chosen) row.FontWeight = FontWeights.Bold;
                row.MouseEnter += (_, _) =>
                {
                    if (Xp) { row.Background = XpSelection; row.Foreground = Brushes.White; }
                    else row.Foreground = Info;
                };
                row.MouseLeave += (_, _) =>
                {
                    row.Background = Brushes.Transparent;
                    row.Foreground = Ink;
                };
                row.MouseLeftButtonUp += (_, e) =>
                {
                    e.Handled = true;
                    popup!.IsOpen = false;
                    if (edit is not null) { edit.Text = name; return; }
                    current = name;
                    shown!.Text = name;
                    set(name);
                    changed();
                };
                stack.Children.Add(row);
            }
            var scroll = new ScrollViewer
            {
                Content = stack, MaxHeight = 220, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Focusable = false,
            };
            FrameworkElement body;
            if (Xp) body = XpSkin.Box(scroll);
            else
            {
                var fill = CatStyle.Fill is SolidColorBrush s ? Color.FromRgb(s.Color.R, s.Color.G, s.Color.B) : Colors.Black;
                body = new Border { Background = new SolidColorBrush(fill), BorderBrush = Line, BorderThickness = new Thickness(1), Child = scroll };
            }
            body.MinWidth = frame.ActualWidth;
            popup = new Popup
            {
                PlacementTarget = frame, Placement = PlacementMode.Bottom, StaysOpen = false, AllowsTransparency = true,
                PopupAnimation = PopupAnimation.None, Child = body, IsOpen = true,
            };
        }
        if (editable) arrow.MouseLeftButtonUp += (_, _) => Open();
        else inner.MouseLeftButtonUp += (_, _) => Open();
        return frame;
    }

    // --- slider -----------------------------------------------------------------------------

    public FrameworkElement Slider(double min, double max, double value, double step, Func<double, string> format, Action<double> set)
    {
        var label = CatStyle.Text(format(Math.Clamp(value, min, max)), Dim, 12);
        label.Width = 52;
        label.TextAlignment = TextAlignment.Right;
        var bar = new TrackBar { Min = min, Max = max, Step = step, Value = Math.Clamp(value, min, max) };
        bar.Moved = v =>
        {
            label.Text = format(v);
            set(v);
            changed();
        };
        var panel = new DockPanel();
        DockPanel.SetDock(label, Dock.Right);
        panel.Children.Add(label);
        panel.Children.Add(bar);
        return panel;
    }

    /// <summary>Terminal skin: cells that fill up. XP skin: a groove with its thumb.</summary>
    private sealed class TrackBar : FrameworkElement
    {
        public double Min, Max, Step, Value;
        public Action<double>? Moved;
        private bool _drag;

        public TrackBar()
        {
            Height = 22;
            MinWidth = 120;
            Cursor = Cursors.Hand;
            Margin = new Thickness(0, 0, 8, 0);
        }

        private double Fraction => Max > Min ? (Value - Min) / (Max - Min) : 0;

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));
            if (Xp)
            {
                var edge = new Pen(XpGroove, 1);
                dc.DrawRectangle(Brushes.White, edge, new Rect(5.5, h / 2 - 2, Math.Max(0, w - 11), 4));
                double x = 5.5 + Fraction * Math.Max(0, w - 11);
                dc.DrawRoundedRectangle(XpThumb, new Pen(XpThumbEdge, 1), new Rect(x - 5.5, h / 2 - 9.5, 11, 19), 2, 2);
                return;
            }
            const double cell = 9, gap = 3;
            int count = Math.Max(1, (int)((w + gap) / (cell + gap)));
            int full = (int)Math.Round(Fraction * count);
            for (int i = 0; i < count; i++)
            {
                bool on = i < full || (i == 0 && Fraction > 0);
                if (!on) dc.PushOpacity(0.3);
                dc.DrawRectangle(on ? Ink : Dim, null, new Rect(i * (cell + gap), h / 2 - 5, cell, 10));
                if (!on) dc.Pop();
            }
        }

        private void Set(Point p)
        {
            double w = ActualWidth;
            double fraction = Xp ? (p.X - 5.5) / Math.Max(1, w - 11) : p.X / Math.Max(1, w);
            double raw = Min + Math.Clamp(fraction, 0, 1) * (Max - Min);
            double v = Math.Round(Math.Round((raw - Min) / Step) * Step + Min, 3);
            v = Math.Clamp(v, Min, Max);
            if (v == Value) return;
            Value = v;
            InvalidateVisual();
            Moved?.Invoke(Math.Round(v, 2));
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            _drag = CaptureMouse();
            Set(e.GetPosition(this));
            e.Handled = true;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (_drag) Set(e.GetPosition(this));
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            _drag = false;
            ReleaseMouseCapture();
        }
    }

    // --- colors -----------------------------------------------------------------------------

    /// <summary>
    /// A hex color field with a swatch; only valid colors are saved. Clicking the swatch opens a
    /// color picker that previews live and puts the old color back on Cancel.
    /// </summary>
    public FrameworkElement ColorField(string value, string defaultValue, Action<string> set)
    {
        var swatch = new Border
        {
            Width = 22, Height = 22, Margin = new Thickness(0, 0, 8, 0), BorderBrush = Line, BorderThickness = new Thickness(1),
            Cursor = Cursors.Hand, ToolTip = "Pick a color", CornerRadius = Xp ? new CornerRadius(0) : new CornerRadius(0),
        };
        var (frame, box) = Field(value, 110);
        swatch.MouseLeftButtonUp += (_, _) =>
        {
            var before = box.Text;
            var picker = new ColorPickerWindow(TryColor(before.Trim()) ?? Colors.White, TryColor(defaultValue) ?? Colors.White,
                c => box.Text = Hex(c)) { Owner = owner };
            if (picker.ShowDialog() != true) box.Text = before;
        };
        void Paint()
        {
            var color = TryColor(box.Text.Trim());
            swatch.Background = color is { } c ? new SolidColorBrush(c) : Brushes.Transparent;
            box.Foreground = color is null ? CatStyle.Accent : Ink;
        }
        Paint();
        box.TextChanged += (_, _) =>
        {
            Paint();
            var text = box.Text.Trim();
            if (TryColor(text) is null) return;
            set(text);
            changed();
        };
        var panel = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left };
        panel.Children.Add(swatch);
        panel.Children.Add(frame);
        return panel;
    }

    private static string Hex(Color c) =>
        c.A == 255 ? $"#{c.R:X2}{c.G:X2}{c.B:X2}" : $"#{c.A:X2}{c.R:X2}{c.G:X2}{c.B:X2}";

    private static Color? TryColor(string s)
    {
        try { return (Color)ColorConverter.ConvertFromString(s); }
        catch { return null; }
    }

    // --- tabs and pages ---------------------------------------------------------------------

    public FrameworkElement Tabs(IReadOnlyList<string> titles, int selected, Action<int> choose)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        for (int i = 0; i < titles.Count; i++)
        {
            int target = i;
            bool chosen = i == selected;
            if (Xp)
            {
                row.Children.Add(XpSkin.Tab(titles[i] == "localsend" ? "LocalSend" : Cap(titles[i]), chosen, () => choose(target)));
                continue;
            }
            // The chosen one reads like what the cat types in its bubble.
            var label = CatStyle.Text(chosen ? $"> {titles[i]}" : titles[i], chosen ? Ink : Dim, 13);
            label.FontWeight = FontWeights.SemiBold;
            label.Margin = new Thickness(0, 0, chosen ? 0 : 14, 0);
            label.Background = Brushes.Transparent;
            label.Cursor = Cursors.Hand;
            if (!chosen)
            {
                label.MouseEnter += (_, _) => label.Foreground = Info;
                label.MouseLeave += (_, _) => label.Foreground = Dim;
            }
            label.MouseLeftButtonUp += (_, _) => choose(target);
            row.Children.Add(label);
            if (!chosen) continue;
            var cursor = CatStyle.Text("▮", Ink, 13);
            cursor.Margin = new Thickness(0, 0, 14, 0);
            row.Children.Add(cursor);
        }
        return row;
    }

    /// <summary>A page that scrolls with the wheel; a thin line at its edge shows where you are.</summary>
    public (FrameworkElement View, StackPanel Page) Scrolling()
    {
        var page = new StackPanel { Margin = new Thickness(2, 4, 14, 12) };
        var scroll = new ScrollViewer { Content = page, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Focusable = false };
        var thumb = new Border
        {
            Width = 3, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
            Background = Dim, Opacity = 0.8, IsHitTestVisible = false, Visibility = Visibility.Collapsed,
        };
        scroll.ScrollChanged += (_, _) =>
        {
            if (scroll.ScrollableHeight <= 1)
            {
                thumb.Visibility = Visibility.Collapsed;
                return;
            }
            double view = scroll.ViewportHeight, extent = scroll.ExtentHeight;
            double height = Math.Max(24, view * view / extent);
            thumb.Height = height;
            thumb.Margin = new Thickness(0, scroll.VerticalOffset / scroll.ScrollableHeight * (view - height), 0, 0);
            thumb.Visibility = Visibility.Visible;
        };
        var grid = new Grid();
        grid.Children.Add(scroll);
        grid.Children.Add(thumb);
        return (grid, page);
    }

    // --- brushes ----------------------------------------------------------------------------

    private static Brush Frozen(string color)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
        brush.Freeze();
        return brush;
    }

    private static Brush Gradient(params (string Color, double At)[] stops)
    {
        var all = stops.Select(s => new GradientStop((Color)ColorConverter.ConvertFromString(s.Color), s.At));
        var brush = new LinearGradientBrush(new GradientStopCollection(all), 90);
        brush.Freeze();
        return brush;
    }
}
