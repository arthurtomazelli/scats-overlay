using System.Drawing;
using System.Windows.Forms;

namespace Overlay.UI;

/// <summary>
/// The widget is click-through, so the tray icon is the only way to interact with it.
/// </summary>
public sealed class TrayIcon : IDisposable
{
    private readonly NotifyIcon _icon;
    private readonly Icon _image;

    public TrayIcon(Action openSettings, Action openConfig, Action reload, Action dumpSensors, Action<bool> previewGameOverlay, Action exit)
    {
        _image = LoadIcon();
        var preview = new ToolStripMenuItem("Preview game overlay") { CheckOnClick = true };
        preview.CheckedChanged += (_, _) => previewGameOverlay(preview.Checked);

        var menu = new ContextMenuStrip();
        var settings = new ToolStripMenuItem("Settings...", null, (_, _) => openSettings());
        settings.Font = new Font(settings.Font, FontStyle.Bold); // the double-click action
        menu.Items.Add(settings);
        menu.Items.Add("Edit config.json", null, (_, _) => openConfig());
        menu.Items.Add("Reload config", null, (_, _) => reload());
        menu.Items.Add("Dump sensors to file", null, (_, _) => dumpSensors());
        menu.Items.Add(preview);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => exit());

        _icon = new NotifyIcon { Icon = _image, Text = "Hardware widget", ContextMenuStrip = menu, Visible = true };
        _icon.DoubleClick += (_, _) => openSettings();
    }

    public void ShowMessage(string text) => _icon.ShowBalloonTip(3000, "Hardware widget", text, ToolTipIcon.None);

    /// <summary>The cat, embedded as cat.ico (also the exe's icon, so the taskbar matches).</summary>
    private static Icon LoadIcon()
    {
        using var stream = typeof(TrayIcon).Assembly.GetManifestResourceStream("cat.ico")!;
        return new Icon(stream, SystemInformation.SmallIconSize);
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
        _image.Dispose();
    }
}
