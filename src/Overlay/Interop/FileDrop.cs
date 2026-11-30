using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;

namespace Overlay.Interop;

/// <summary>
/// Files dragged from Explorer onto a window, through the old WM_DROPFILES message. Unlike OLE
/// drag-and-drop it can be allowed into an elevated process from a normal Explorer.
/// </summary>
internal static class FileDrop
{
    private const int WM_DROPFILES = 0x0233;
    private const uint WM_COPYDATA = 0x004A, WM_COPYGLOBALDATA = 0x0049, MSGFLT_ALLOW = 1;

    [DllImport("shell32.dll")]
    private static extern void DragAcceptFiles(IntPtr hwnd, bool accept);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern uint DragQueryFile(IntPtr drop, uint index, StringBuilder? path, uint length);

    [DllImport("shell32.dll")]
    private static extern void DragFinish(IntPtr drop);

    [DllImport("user32.dll")]
    private static extern bool ChangeWindowMessageFilterEx(IntPtr hwnd, uint message, uint action, IntPtr info);

    [DllImport("ole32.dll")]
    private static extern int RevokeDragDrop(IntPtr hwnd);

    /// <summary>Call once the window has its handle (SourceInitialized or later).</summary>
    public static void Accept(Window window, Action<string[]> dropped)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        RevokeDragDrop(hwnd);
        foreach (uint message in new[] { (uint)WM_DROPFILES, WM_COPYDATA, WM_COPYGLOBALDATA })
            ChangeWindowMessageFilterEx(hwnd, message, MSGFLT_ALLOW, IntPtr.Zero);
        DragAcceptFiles(hwnd, true);
        HwndSource.FromHwnd(hwnd)!.AddHook((IntPtr _, int msg, IntPtr wParam, IntPtr _, ref bool handled) =>
        {
            if (msg != WM_DROPFILES) return IntPtr.Zero;
            var paths = new string[DragQueryFile(wParam, 0xFFFFFFFF, null, 0)];
            for (uint i = 0; i < paths.Length; i++)
            {
                var path = new StringBuilder((int)DragQueryFile(wParam, i, null, 0) + 1);
                DragQueryFile(wParam, i, path, (uint)path.Capacity);
                paths[i] = path.ToString();
            }
            DragFinish(wParam);
            handled = true;
            // Answer Explorer first, then act.
            window.Dispatcher.BeginInvoke(() => dropped(paths));
            return IntPtr.Zero;
        });
    }
}
