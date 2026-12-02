using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Overlay.Config;
using Overlay.Interop;
using static Overlay.Interop.Native;

namespace Overlay.UI;

/// <summary>One page of the cat's menu.</summary>
internal interface ICatTab
{
    string Title { get; }
    /// <summary>Its name in the XP skin's title bar.</summary>
    string Caption { get; }
    FrameworkElement View { get; }
    /// <summary>Something is waiting for an answer here: the menu stays up when focus moves on.</summary>
    bool Holds { get; }
    /// <summary>The tab is on screen now; refresh what may be stale.</summary>
    void Shown();
    void Dropped(string[] paths);
}

/// <summary>
/// The small popup that opens above the cat: a row of tabs and the chosen page. It is hidden rather
/// than closed, so what's going on in a tab (like a transfer) carries on.
/// </summary>
internal sealed class CatMenuWindow : Window
{
    private readonly IReadOnlyList<ICatTab> _tabs;
    private readonly Func<WidgetConfig> _cfg;
    private readonly StackPanel _header = new() { Orientation = Orientation.Horizontal };
    private readonly ContentControl _page = new() { Focusable = false };
    private readonly PixelBox _box = new();
    // Blinks like the one in the cat's thought bubble; only ticking while the menu is up.
    private readonly DispatcherTimer _blink = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private TextBlock? _cursor;
    private int _tab;
    private CatWindow? _anchor;

    /// <summary>Set while a dialog of ours is open, so losing focus to it doesn't hide the menu.</summary>
    public bool Pinned { get; set; }

    public CatMenuWindow(IReadOnlyList<ICatTab> tabs, Func<WidgetConfig> cfg)
    {
        _tabs = tabs;
        _cfg = cfg;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        SizeToContent = SizeToContent.Height;
        Left = Top = -32000;
        Title = "Overlay cat menu";
        FontSize = 12;
        UseLayoutRounding = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);

        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            long ex = GetWindowLongPtr(hwnd, GWL_EXSTYLE);
            SetWindowLongPtr(hwnd, GWL_EXSTYLE, (IntPtr)(ex | WS_EX_TOOLWINDOW));
            FileDrop.Accept(this, paths => _tabs[_tab].Dropped(paths));
        };
        Deactivated += (_, _) => { if (!Pinned && !_tabs.Any(t => t.Holds)) Hide(); };
        // After the layout pass: during the event the window may still have its old height.
        SizeChanged += (_, _) => Dispatcher.BeginInvoke(Place, DispatcherPriority.Loaded);
        _blink.Tick += (_, _) => { if (_cursor is not null) _cursor.Opacity = 1 - _cursor.Opacity; };
        IsVisibleChanged += (_, _) =>
        {
            _anchor?.SetMenuOpen(IsVisible);
            _blink.IsEnabled = IsVisible;
        };
        // Esc in a text box belongs to the box (it drops what is being typed), not to the menu.
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape && e.OriginalSource is not TextBox) Hide(); };
        Restyle();
    }

    private TextBlock? _caption;

    /// <summary>The pixel box around the tabs and the page, or the XP skin's window.</summary>
    private void Frame()
    {
        // The pieces that outlive a frame leave the old one first.
        (_header.Parent as Panel)?.Children.Remove(_header);
        if (_header.Parent is Decorator tabsHolder) tabsHolder.Child = null;
        (_page.Parent as Panel)?.Children.Remove(_page);
        if (_page.Parent is Decorator pageHolder) pageHolder.Child = null;
        _box.Child = null;

        Width = CatStyle.Xp ? 340 : 330;
        _caption = null;
        if (CatStyle.Xp)
        {
            _caption = XpSkin.Caption();
            Content = XpSkin.Window(_caption, Hide, _header, _page);
            return;
        }
        var top = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        var body = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        body.Children.Add(top);
        var close = (TextBlock)CatStyle.Button("x", Hide);
        close.FontSize = 13; // the title's size, so the two sit on one line
        DockPanel.SetDock(close, Dock.Right);
        top.Children.Add(close);
        top.Children.Add(_header);
        body.Children.Add(_page);
        _box.Child = body;
        Content = _box;
    }

    /// <summary>Takes the cat's current font and color; they can change while we're hidden.</summary>
    private void Restyle()
    {
        CatStyle.Apply(_cfg());
        FontFamily = CatStyle.Font;
        Foreground = CatStyle.Ink;
        Frame();
        _box.InvalidateVisual();
        Select(_tab);
    }

    public void Toggle(CatWindow cat)
    {
        if (IsVisible) Hide();
        else ShowAt(cat);
    }

    private void Anchor(CatWindow cat)
    {
        if (_anchor != cat) _anchor?.SetMenuOpen(false);
        _anchor = cat;
        if (IsVisible) cat.SetMenuOpen(true);
    }

    public void ShowAt(CatWindow cat)
    {
        Anchor(cat);
        Restyle();
        ShowActivated = true;
        Show();
        Activate();
        Place();
        _tabs[_tab].Shown();
    }

    /// <summary>Comes up by itself to show news, without taking the keyboard from what's being typed.</summary>
    public void Announce(CatWindow cat, ICatTab tab)
    {
        int index = _tabs.ToList().IndexOf(tab);
        if (IsVisible)
        {
            if (index >= 0 && index != _tab) Select(index);
            return;
        }
        Anchor(cat);
        _tab = Math.Max(0, index);
        Restyle();
        ShowActivated = false;
        Show();
        Place();
        _tabs[_tab].Shown();
    }

    public void DropOn(CatWindow cat, string[] paths)
    {
        _tabs[_tab].Dropped(paths);
        ShowAt(cat);
    }

    private void Select(int index)
    {
        _tab = index;
        _header.Children.Clear();
        _cursor = null;
        if (_caption is not null) _caption.Text = _tabs[index].Caption;
        for (int i = 0; i < _tabs.Count; i++)
        {
            int target = i;
            // The chosen tab reads like what the cat types in its bubble.
            bool chosen = i == _tab;
            if (CatStyle.Xp)
            {
                _header.Children.Add(XpSkin.Tab(_tabs[i].Title, chosen, () => { Select(target); _tabs[target].Shown(); }));
                continue;
            }
            var label = CatStyle.Text(chosen ? $"> {_tabs[i].Title}" : _tabs[i].Title, chosen ? CatStyle.Ink : CatStyle.Dim, 13);
            label.FontWeight = FontWeights.SemiBold;
            label.Margin = new Thickness(0, 0, chosen ? 0 : 12, 0);
            label.Background = Brushes.Transparent;
            label.Cursor = Cursors.Hand;
            label.MouseLeftButtonUp += (_, _) => { Select(target); _tabs[target].Shown(); };
            _header.Children.Add(label);
            if (!chosen) continue;
            // Its own element, hidden by opacity, so blinking doesn't shift what follows.
            _cursor = CatStyle.Text("▮", CatStyle.Ink, 13);
            _cursor.Margin = new Thickness(0, 0, 12, 0);
            _header.Children.Add(_cursor);
        }
        _page.Content = _tabs[index].View;
    }

    /// <summary>Just above the cat, kept inside its screen.</summary>
    private void Place()
    {
        if (_anchor is null || !IsVisible) return;
        var hwnd = new WindowInteropHelper(this).Handle;
        var seat = _anchor.HomeSeat;
        var area = Screens.ByName(_anchor.ScreenName).WorkingArea;
        var (width, height) = WindowPlacement.GetPixelSize(hwnd);
        int x = Math.Clamp((seat.BodyLeft + seat.BodyRight - width) / 2, area.Left + 8, Math.Max(area.Left + 8, area.Right - width - 8));
        int y = Math.Max(area.Top + 8, seat.Top - height - 2);
        WindowPlacement.MoveTo(hwnd, x, y);
    }
}
