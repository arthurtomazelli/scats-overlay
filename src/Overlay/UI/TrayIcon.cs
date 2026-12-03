using System.Drawing;
using System.Windows.Forms;

namespace Overlay.UI;

/// <summary>
/// The widget is click-through, so the tray icon is the only way to interact with it.
/// </summary>
public sealed class TrayIcon : IDisposable
{
    private readonly NotifyIcon _icon;
    private readonly Dictionary<string, Icon> _icons = new();

    public TrayIcon(Action openSettings, Action openConfig, Action reload, Action dumpSensors, Action<bool> previewGameOverlay, Action exit)
    {
        foreach (var name in new[] { "cat", "dog", "zeus" }) _icons[name] = AppIcons.Load(name, SystemInformation.SmallIconSize);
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

        _icon = new NotifyIcon { Icon = _icons["cat"], Text = "Hardware widget", ContextMenuStrip = menu, Visible = true };
        _icon.DoubleClick += (_, _) => openSettings();
    }

    /// <summary>The icon of the skin in use (see <see cref="AppIcons.NameOf"/>).</summary>
    public void SetSkin(string name) => _icon.Icon = _icons[name];

    public void ShowMessage(string text) => _icon.ShowBalloonTip(3000, "Hardware widget", text, ToolTipIcon.None);

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
        foreach (var icon in _icons.Values) icon.Dispose();
    }
}
