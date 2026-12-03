using Overlay.Config;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Overlay.UI;

/// <summary>
/// The app's icon, the cat's or (in flash or zeus mode) the dog's: for the tray, and for the title and
/// taskbar button of our windows. The .exe's own icon on disk stays the cat's.
/// </summary>
internal static class AppIcons
{
    private const int WM_SETICON = 0x0080, ICON_SMALL = 0, ICON_BIG = 1;

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam);

    // The icon handles have to outlive the call that hands them to the window.
    private static readonly ConditionalWeakTable<Window, object> Held = new();

    /// <summary>The icon's name for the skin in use: "cat", "dog" (flash) or "zeus".</summary>
    public static string NameOf(CatConfig cat) => !cat.Dog ? "cat" : cat.Zeus ? "zeus" : "dog";

    public static System.Drawing.Icon Load(string name, System.Drawing.Size size)
    {
        using var stream = typeof(AppIcons).Assembly.GetManifestResourceStream(name + ".ico")!;
        return new System.Drawing.Icon(stream, size);
    }

    /// <summary>Sets the window's (and so its taskbar button's) icon, at the sizes Windows asks for.</summary>
    public static void Apply(Window window, string name)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero) return;
        var big = Load(name, System.Windows.Forms.SystemInformation.IconSize);
        var small = Load(name, System.Windows.Forms.SystemInformation.SmallIconSize);
        SendMessage(hwnd, WM_SETICON, ICON_BIG, big.Handle);
        SendMessage(hwnd, WM_SETICON, ICON_SMALL, small.Handle);
        Held.Remove(window);
        Held.Add(window, (big, small));
    }
}
