using System.Drawing;
using System.Windows.Forms;

namespace Overlay.UI;

/// <summary>
/// The widget is click-through, so the tray icon is the only way to interact with it.
/// </summary>
public sealed class TrayIcon : IDisposable
{
    private readonly NotifyIcon _icon;
    private readonly Icon _cat, _dog;

    public TrayIcon(Action openSettings, Action openConfig, Action reload, Action dumpSensors, Action<bool> previewGameOverlay, Action exit)
    {
        _cat = AppIcons.Load(false, SystemInformation.SmallIconSize);
        _dog = AppIcons.Load(true, SystemInformation.SmallIconSize);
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

        _icon = new NotifyIcon { Icon = _cat, Text = "Hardware widget", ContextMenuStrip = menu, Visible = true };
        _icon.DoubleClick += (_, _) => openSettings();
    }

    /// <summary>The cat's icon, or the dog's while flash mode is on.</summary>
    public void SetDog(bool dog) => _icon.Icon = dog ? _dog : _cat;

    public void ShowMessage(string text) => _icon.ShowBalloonTip(3000, "Hardware widget", text, ToolTipIcon.None);

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
        _cat.Dispose();
        _dog.Dispose();
    }
}
