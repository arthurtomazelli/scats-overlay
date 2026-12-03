using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Overlay.Interop;
using static Overlay.Interop.Native;

namespace Overlay.UI;

/// <summary>
/// The cat's own window lets clicks through, so while the cat menu is on, this all but invisible
/// window follows the seated cat and takes the clicks and file drops. Out of the way whenever the
/// cat isn't sitting in its spot.
/// </summary>
internal sealed class CatHitWindow : Window
{
    private const uint GW_HWNDPREV = 3;

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr hwnd, uint command);

    private const int VK_CONTROL = 0x11;

    // This window never has the keyboard, so WPF's own modifier state would be stale.
    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int key);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hwnd);

    // A secret: right after the cat is tucked down (right click) it holds the keyboard for a few
    // seconds, and typing this turns it into the dog (and back). Only keys sent to this window are
    // seen, only while it holds the keyboard, and only the last few letters are kept in memory.
    // Each secret word picks its skin (typing "cat" goes back to the cat). Add a word here to add a skin.
    public static readonly string[] Skins = ["cat", "flash", "zeus"];
    private static readonly int LongestSkin = Skins.Max(s => s.Length);
    private static readonly TimeSpan ListenFor = TimeSpan.FromSeconds(6);

    private readonly DispatcherTimer _follow = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private readonly DispatcherTimer _listen = new() { Interval = ListenFor };
    private readonly System.Text.StringBuilder _typed = new();
    private IntPtr _hwnd;
    private IntPtr _previous;
    private bool _listening;

    public CatHitWindow(CatWindow cat, Action<CatWindow> clicked, Action<CatWindow> rightClicked,
        Action<CatWindow, string[]> dropped, Action<CatWindow, string> secret)
    {
        Cat = cat;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        // Alpha 1, not 0: fully transparent pixels would let the mouse through.
        Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0));
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Focusable = false;
        Width = Height = 1;
        Left = Top = -32000;
        Title = "Overlay cat menu spot";
        Cursor = System.Windows.Input.Cursors.Hand;
        MouseLeftButtonUp += (_, _) =>
        {
            // With Ctrl it's only a pat: the cat squishes (it sees every click) and no menu opens.
            if (GetAsyncKeyState(VK_CONTROL) >= 0) clicked(Cat);
        };
        MouseRightButtonUp += (_, _) =>
        {
            rightClicked(Cat);
            BeginListening();
        };
        PreviewKeyDown += (_, e) => OnKey(e, secret);
        Deactivated += (_, _) => EndListening(restoreFocus: false);
        _listen.Tick += (_, _) => EndListening(restoreFocus: true);

        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            long ex = GetWindowLongPtr(_hwnd, GWL_EXSTYLE);
            SetWindowLongPtr(_hwnd, GWL_EXSTYLE, (IntPtr)(ex | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE));
            FileDrop.Accept(this, paths => dropped(Cat, paths));
            _follow.Start();
        };
        _follow.Tick += (_, _) => Follow();
        Closed += (_, _) => _follow.Stop();
    }

    public CatWindow Cat { get; }

    /// <summary>Takes the keyboard for a few seconds (this window is normally never activated).</summary>
    private void BeginListening()
    {
        if (_hwnd == IntPtr.Zero) return;
        if (!_listening) _previous = GetForegroundWindow();
        _listening = true;
        _typed.Clear();
        long ex = GetWindowLongPtr(_hwnd, GWL_EXSTYLE);
        SetWindowLongPtr(_hwnd, GWL_EXSTYLE, (IntPtr)(ex & ~(long)WS_EX_NOACTIVATE));
        Focusable = true;
        _listen.Stop();
        _listen.Start();
        Activate();
        Focus();
    }

    private void EndListening(bool restoreFocus)
    {
        if (!_listening) return;
        _listening = false;
        _listen.Stop();
        _typed.Clear();
        long ex = GetWindowLongPtr(_hwnd, GWL_EXSTYLE);
        SetWindowLongPtr(_hwnd, GWL_EXSTYLE, (IntPtr)(ex | WS_EX_NOACTIVATE));
        Focusable = false;
        // Hand the keyboard back to what had it, if nothing else has taken it since.
        if (restoreFocus && _previous != IntPtr.Zero && GetForegroundWindow() == _hwnd) SetForegroundWindow(_previous);
    }

    private void OnKey(KeyEventArgs e, Action<CatWindow, string> secret)
    {
        if (!_listening) return;
        e.Handled = true;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.Escape)
        {
            EndListening(restoreFocus: true);
            return;
        }
        if (key is < Key.A or > Key.Z)
        {
            _typed.Clear();
            return;
        }
        _typed.Append((char)('a' + (key - Key.A)));
        if (_typed.Length > LongestSkin) _typed.Remove(0, _typed.Length - LongestSkin);
        _listen.Stop(); // every key buys a few more seconds
        _listen.Start();
        var typed = _typed.ToString();
        var skin = Skins.FirstOrDefault(s => typed.EndsWith(s, StringComparison.Ordinal));
        if (skin is null) return;
        EndListening(restoreFocus: true);
        secret(Cat, skin);
    }

    private void Follow()
    {
        // Nor under a popup: a click there is meant for the popup.
        if (Cat.UnderPopup || Cat.Seated is not { } seat)
        {
            WindowPlacement.MoveTo(_hwnd, -32000, -32000);
            return;
        }
        SetWindowPos(_hwnd, IntPtr.Zero, seat.BodyLeft, seat.Top, seat.BodyRight - seat.BodyLeft, seat.Floor - seat.Top,
            SWP_NOZORDER | SWP_NOACTIVATE | SWP_NOOWNERZORDER);
        // Directly above the cat, so whatever covers the cat covers this too.
        var above = GetWindow(Cat.Handle, GW_HWNDPREV);
        if (above != _hwnd && above != IntPtr.Zero)
            SetWindowPos(_hwnd, above, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
    }
}
