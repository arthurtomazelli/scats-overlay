using System.Runtime.InteropServices;
using System.Windows;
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

    private readonly DispatcherTimer _follow = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private IntPtr _hwnd;

    public CatHitWindow(CatWindow cat, Action<CatWindow> clicked, Action<CatWindow> rightClicked,
        Action<CatWindow, string[]> dropped)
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
        MouseRightButtonUp += (_, _) => rightClicked(Cat);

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
