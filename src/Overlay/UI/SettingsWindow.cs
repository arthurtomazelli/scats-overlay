using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Overlay.Config;
using Overlay.Sensors;

namespace Overlay.UI;

/// <summary>
/// Settings editor opened from the tray. Edits a copy of the config and saves it shortly after
/// every change; the store's file watcher then applies it live, just like a hand edit of the JSON.
/// It is drawn in the cat menu's skin: a terminal box, or a Windows XP window.
/// </summary>
public sealed class SettingsWindow : Window
{
    private static readonly (string Id, string Name)[] AllMetrics =
    [
        ("cpu", "CPU"), ("gpu", "GPU"), ("ram", "Memory"), ("disk", "Disk activity"),
        ("drives", "Free space"), ("net", "Network"), ("fans", "Fans"), ("uptime", "Uptime"),
        ("divider", "Divider line"), ("external", "External rows"),
    ];

    private static readonly string[] MonitorChoices = ["primary", "all"];
    private static readonly string[] TabNames = ["general", "widget", "stats", "cat", "localsend"];

    private static readonly Lazy<string[]> FontNames =
        new(() => Fonts.SystemFontFamilies.Select(f => f.Source).OrderBy(n => n).ToArray());

    /// <summary>A fresh config, for each setting's default value.</summary>
    private static readonly WidgetConfig Defaults = new();

    private readonly ConfigStore _store;
    private readonly Action _openJson;
    private readonly Func<IReadOnlyList<ExternalRow>> _externalRows;
    private readonly DispatcherTimer _save;
    private WidgetConfig _cfg;
    private Kit _k = null!;
    private int _tab;
    private bool _confirmReset;

    /// <summary>The skin changed while this is open: follow it (and keep it, whatever is saved from here).</summary>
    public void SetSkin(bool dog, bool zeus)
    {
        _cfg.Cat.Dog = dog;
        _cfg.Cat.Zeus = zeus;
        AppIcons.Apply(this, AppIcons.NameOf(_cfg.Cat));
    }

    public SettingsWindow(ConfigStore store, Action openJson, Func<IReadOnlyList<ExternalRow>> externalRows)
    {
        _externalRows = externalRows;
        _store = store;
        _openJson = openJson;
        _cfg = store.CloneCurrent();
        SourceInitialized += (_, _) => AppIcons.Apply(this, AppIcons.NameOf(_cfg.Cat));

        Title = "Overlay settings";
        Width = 540;
        Height = 680;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        UseLayoutRounding = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);

        // Saving on every keystroke or slider tick would rebuild the widget constantly.
        _save = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        _save.Tick += (_, _) =>
        {
            _save.Stop();
            _store.Save(_cfg);
        };
        Closing += (_, _) =>
        {
            if (!_save.IsEnabled) return;
            _save.Stop();
            _store.Save(_cfg);
        };
        // Esc closes, except in a text box, where it only means "done typing".
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            if (e.OriginalSource is TextBox) Keyboard.ClearFocus();
            else Close();
        };

        Build();
    }

    private void Changed()
    {
        _save.Stop();
        _save.Start();
    }

    // --- frame -----------------------------------------------------------------------------

    private void Build()
    {
        CatStyle.Apply(_cfg);
        FontFamily = CatStyle.Font;
        Foreground = CatStyle.Ink;
        FontSize = 12;
        _k = new Kit(this, Changed);

        var (view, page) = _k.Scrolling();
        switch (_tab)
        {
            case 0: GeneralTab(page); break;
            case 1: WidgetTab(page); break;
            case 2: StatsTab(page); break;
            case 3: CatTab(page); break;
            default: LocalSendTab(page); break;
        }
        var tabs = _k.Tabs(TabNames, _tab, i => { _tab = i; _confirmReset = false; Build(); });
        var footer = Footer();

        if (CatStyle.Xp)
        {
            var body = new DockPanel();
            DockPanel.SetDock(footer, Dock.Bottom);
            body.Children.Add(footer);
            body.Children.Add(view);
            var caption = XpSkin.Caption();
            caption.Text = "Overlay settings";
            Content = XpSkin.Window(caption, Close, tabs, body, DragWindow, tail: false);
            return;
        }

        var close = (TextBlock)CatStyle.Button("x", Close); // the terminal skin's button is a TextBlock
        close.FontSize = 13;
        var title = CatStyle.Text("> settings", CatStyle.Ink, 13);
        title.FontWeight = FontWeights.SemiBold;
        var head = new DockPanel { Background = Brushes.Transparent, Margin = new Thickness(0, 0, 0, 10) };
        DockPanel.SetDock(close, Dock.Right);
        head.Children.Add(close);
        head.Children.Add(title);
        head.MouseLeftButtonDown += (_, e) =>
        {
            if (e.OriginalSource != close && e.ButtonState == MouseButtonState.Pressed) DragWindow();
        };

        var rule = new Border { Height = 1, Background = CatStyle.Dim, Opacity = 0.5, Margin = new Thickness(0, 8, 0, 6) };
        var root = new DockPanel();
        DockPanel.SetDock(head, Dock.Top);
        DockPanel.SetDock(tabs, Dock.Top);
        DockPanel.SetDock(rule, Dock.Top);
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(head);
        root.Children.Add(tabs);
        root.Children.Add(rule);
        root.Children.Add(footer);
        root.Children.Add(view);
        Content = new PixelBox { Tailed = false, Opaque = true, Child = root };
    }

    private void DragWindow()
    {
        try { DragMove(); }
        catch (InvalidOperationException) { } // the button was already up
    }

    private FrameworkElement Footer()
    {
        var row = new DockPanel { Margin = new Thickness(0, 10, 0, 0), LastChildFill = false };
        void Right(FrameworkElement e)
        {
            DockPanel.SetDock(e, Dock.Right);
            row.Children.Add(e);
        }
        void Left(FrameworkElement e)
        {
            DockPanel.SetDock(e, Dock.Left);
            row.Children.Add(e);
        }

        Right(_k.Button("Close", Close));
        if (_confirmReset)
        {
            Right(_k.Button("No", () => { _confirmReset = false; Build(); }));
            Right(_k.Button("Yes", RestoreDefaults));
            var ask = CatStyle.Text(Kit.Case("Reset every setting to its default?"), CatStyle.Accent, 12);
            Left(ask);
            return row;
        }
        Right(_k.Button("Restore defaults", () => { _confirmReset = true; Build(); }));
        Right(_k.Button("Open config.json", _openJson));
        Left(CatStyle.Text(Kit.Case("Changes apply right away."), CatStyle.Dim, 12));
        return row;
    }

    private void RestoreDefaults()
    {
        _confirmReset = false;
        _cfg = new WidgetConfig();
        _store.Save(_cfg);
        Build();
    }

    // --- tabs ------------------------------------------------------------------------------

    private void GeneralTab(StackPanel p)
    {
        p.Children.Add(_k.Section("show", first: true));
        p.Children.Add(_k.Toggle("Show the widget", _cfg.ShowWidget, v => _cfg.ShowWidget = v));
        p.Children.Add(_k.Toggle("Show the cat", _cfg.Cat.Enabled, v => _cfg.Cat.Enabled = v));
        p.Children.Add(_k.Toggle("Cat only", _cfg.CatOnly, v => _cfg.CatOnly = v));
        p.Children.Add(_k.Hint("Cat only: no stats, no admin prompt (from the next start), and only CPU load is read. Doesn't need PawnIO.", Kit.ToggleIndent));

        p.Children.Add(_k.Section("on start (after a restart)"));
        p.Children.Add(_k.Toggle("Run as admin (CPU temps, clocks, power, fans)", _cfg.RequireAdmin, v => _cfg.RequireAdmin = v));
        p.Children.Add(_k.Toggle("Software rendering (lowest GPU use)", _cfg.SoftwareRendering, v => _cfg.SoftwareRendering = v));
        p.Children.Add(_k.Toggle("Tray icon", _cfg.TrayIcon, v => _cfg.TrayIcon = v));
        p.Children.Add(_k.Hint("Without the tray icon this window can only be reached by editing config.json.", Kit.ToggleIndent));

        // Only when running from a clone of the repository: that is what gets updated.
        if (FindUpdater() is { } updater)
        {
            p.Children.Add(_k.Section("update"));
            var update = _k.Button("Update and restart", () => Update(updater));
            update.Margin = new Thickness(0, 0, 0, 8);
            update.HorizontalAlignment = HorizontalAlignment.Left;
            p.Children.Add(update);
            p.Children.Add(_k.Hint("Gets the latest version from git, rebuilds and starts again. Needs git and the .NET SDK."));
        }
    }

    private void WidgetTab(StackPanel p)
    {
        p.Children.Add(_k.Section("placement", first: true));
        p.Children.Add(_k.Row("Position", _k.Dropdown(Enum.GetValues<Position>().Select(v => v.ToString()), _cfg.Position.ToString(),
            v => _cfg.Position = Enum.Parse<Position>(v))));
        p.Children.Add(_k.Row("Offset X", _k.Integer(_cfg.OffsetX, v => _cfg.OffsetX = v)));
        p.Children.Add(_k.Row("Offset Y", _k.Integer(_cfg.OffsetY, v => _cfg.OffsetY = v)));
        p.Children.Add(_k.Row("Monitors", _k.Dropdown(MonitorChoices, _cfg.Monitors, v => _cfg.Monitors = v, editable: true)));
        p.Children.Add(_k.Hint("\"primary\", \"all\", or monitor numbers like \"1,2\".", Kit.RowIndent));

        p.Children.Add(_k.Section("text"));
        p.Children.Add(_k.Row("Font", _k.Dropdown(FontNames.Value, _cfg.FontFamily, v => _cfg.FontFamily = v, editable: true)));
        p.Children.Add(_k.Row("Font weight", _k.Dropdown(["Thin", "ExtraLight", "Light", "Normal", "Medium", "SemiBold", "Bold"],
            _cfg.FontWeight, v => _cfg.FontWeight = v)));
        p.Children.Add(_k.Row("Font size", _k.Slider(10, 32, _cfg.FontSize, 1, v => v.ToString("0"), v => _cfg.FontSize = v)));
        p.Children.Add(_k.Row("Text color", _k.ColorField(_cfg.TextColor, Defaults.TextColor, v => _cfg.TextColor = v)));

        p.Children.Add(_k.Section("look"));
        p.Children.Add(_k.Row("Opacity", _k.Slider(0.1, 1, _cfg.Opacity, 0.05, Percent, v => _cfg.Opacity = v)));
        p.Children.Add(_k.Row("Shadow", _k.Slider(0, 1, _cfg.ShadowOpacity, 0.05, Percent, v => _cfg.ShadowOpacity = v)));
        p.Children.Add(_k.Row("Accent color", _k.ColorField(_cfg.AccentColor, Defaults.AccentColor, v => _cfg.AccentColor = v)));
        p.Children.Add(_k.Toggle("Sparklines (tiny history graphs)", _cfg.Sparklines, v => _cfg.Sparklines = v));
    }

    private void StatsTab(StackPanel p)
    {
        p.Children.Add(_k.Section("rows", first: true));
        p.Children.Add(_k.Hint("Tick what to show; the arrows set the order. Rows your hardware doesn't report stay hidden."));
        var list = new StackPanel();
        p.Children.Add(list);

        // Shown rows in their current order, then the hidden ones.
        var order = _cfg.Metrics.Where(id => AllMetrics.Any(m => m.Id == id)).ToList();
        order.AddRange(AllMetrics.Select(m => m.Id).Where(id => !order.Contains(id)));
        var shown = _cfg.Metrics.ToHashSet();

        void Save() => _cfg.Metrics = order.Where(shown.Contains).ToList();
        void Fill()
        {
            list.Children.Clear();
            for (int i = 0; i < order.Count; i++)
            {
                int index = i;
                var id = order[i];
                var row = new DockPanel { Margin = new Thickness(0, 1, 0, 1) };
                var down = _k.Arrow("▼", index < order.Count - 1, () => Move(index, index + 1));
                var up = _k.Arrow("▲", index > 0, () => Move(index, index - 1));
                DockPanel.SetDock(down, Dock.Right);
                DockPanel.SetDock(up, Dock.Right);
                row.Children.Add(down);
                row.Children.Add(up);
                row.Children.Add(_k.Toggle(AllMetrics.First(m => m.Id == id).Name, shown.Contains(id), v =>
                {
                    if (v) shown.Add(id); else shown.Remove(id);
                    Save();
                }, margin: 3));
                list.Children.Add(row);
            }
        }
        void Move(int from, int to)
        {
            (order[from], order[to]) = (order[to], order[from]);
            Save();
            Fill();
            Changed();
        }
        Fill();

        p.Children.Add(_k.Section("sensors"));
        p.Children.Add(_k.Row("Update every (ms)", _k.Integer(_cfg.PollIntervalMs, v => _cfg.PollIntervalMs = Math.Max(200, v))));
        p.Children.Add(_k.Row("GPU", _k.Dropdown(["auto"], _cfg.Gpu, v => _cfg.Gpu = v, editable: true)));
        p.Children.Add(_k.Hint("\"auto\" prefers a discrete GPU; otherwise part of the GPU's name.", Kit.RowIndent));

        var t = _cfg.Thresholds;
        p.Children.Add(_k.Section("turns the accent color at"));
        p.Children.Add(_k.Row("Load (%)", _k.Decimal(t.Load, v => t.Load = v)));
        p.Children.Add(_k.Row("CPU temp (°C)", _k.Decimal(t.CpuTemp, v => t.CpuTemp = v)));
        p.Children.Add(_k.Row("GPU temp (°C)", _k.Decimal(t.GpuTemp, v => t.GpuTemp = v)));
        p.Children.Add(_k.Row("RAM used (%)", _k.Decimal(t.RamPercent, v => t.RamPercent = v)));
        p.Children.Add(_k.Row("VRAM used (%)", _k.Decimal(t.VramPercent, v => t.VramPercent = v)));
        p.Children.Add(_k.Row("Drive free below (%)", _k.Decimal(t.DriveFreePercent, v => t.DriveFreePercent = v)));

        ExternalSection(p);
    }

    /// <summary>Rows another program on this PC sends: where to get them, and how they are named and grouped.</summary>
    private void ExternalSection(StackPanel p)
    {
        p.Children.Add(_k.Section("external rows"));
        p.Children.Add(_k.Row("Local address", _k.Text(_cfg.External.Url, v => _cfg.External.Url = v)));
        p.Children.Add(_k.Hint("JSON from a program on this PC (http://127.0.0.1:...). Tick \"External rows\" above to show it."));

        // One name box per row the program is sending right now, plus any already renamed.
        var labels = _cfg.External.Labels ??= [];
        var groups = _cfg.External.Groups ??= [];
        var live = _externalRows();
        var current = live.ToDictionary(r => r.Id, r => r.Label);
        var children = live.Where(r => r.Child).Select(r => r.Id).Union(groups.Keys).ToHashSet();
        var ids = current.Keys.Union(labels.Keys).Union(groups.Keys).ToList();
        if (ids.Count > 0)
            p.Children.Add(_k.Hint("Name (empty = the program's own) and, for nested rows, a group. Rows with the " +
                                   "same group are listed together. Reopen settings to list new rows."));
        foreach (var id in ids)
        {
            FrameworkElement Entry(Dictionary<string, string> into, string tip)
            {
                var (frame, box) = _k.Field(into.GetValueOrDefault(id, ""));
                frame.ToolTip = tip;
                box.TextChanged += (_, _) =>
                {
                    var text = box.Text.Trim();
                    if (text.Length > 0) into[id] = text; else into.Remove(id);
                    Changed();
                };
                return frame;
            }

            var fields = new Grid();
            fields.ColumnDefinitions.Add(new ColumnDefinition());
            fields.ColumnDefinitions.Add(new ColumnDefinition());
            fields.Children.Add(Entry(labels, "Name"));
            if (children.Contains(id))
            {
                var group = Entry(groups, "Group");
                group.Margin = new Thickness(6, 0, 0, 0);
                Grid.SetColumn(group, 1);
                fields.Children.Add(group);
            }
            p.Children.Add(_k.Row(current.GetValueOrDefault(id, id), fields));
        }
    }

    private void CatTab(StackPanel p)
    {
        var c = _cfg.Cat;
        p.Children.Add(_k.Section("look", first: true));
        // The window itself is drawn in this skin, so it is redrawn when it changes.
        p.Children.Add(_k.Row("Skin", _k.Dropdown(["default", "xp"], c.Skin, v => { c.Skin = v; Build(); })));
        p.Children.Add(_k.Hint("For the thought bubble, the LocalSend menu and this window.", Kit.RowIndent));
        p.Children.Add(_k.Row("Size", _k.Slider(0.5, 3, c.Scale, 0.1, v => $"{v:0.0}×", v => c.Scale = v)));
        p.Children.Add(_k.Row("Light color", _k.ColorField(c.LightColor, Defaults.Cat.LightColor, v => c.LightColor = v)));
        p.Children.Add(_k.Toggle("Softer color over the desktop and terminals", c.AdaptToBackground, v => c.AdaptToBackground = v));

        p.Children.Add(_k.Section("place"));
        p.Children.Add(_k.Row("Monitors", _k.Dropdown(MonitorChoices, c.Monitors, v => c.Monitors = v, editable: true)));
        p.Children.Add(_k.Row("From the edge (px)", _k.Integer(c.OffsetX, v => c.OffsetX = v)));
        p.Children.Add(_k.Toggle("Mirror (sit at the left end of the taskbar)", c.Flip, v => c.Flip = v));
        p.Children.Add(_k.Toggle("Stay above windows", c.Topmost, v => c.Topmost = v));

        p.Children.Add(_k.Section("behavior"));
        p.Children.Add(_k.Row("Pose", _k.Dropdown(["auto", "sit", "sleep"], c.Pose, v => c.Pose = v)));
        p.Children.Add(_k.Hint("\"auto\" sits and takes random naps.", Kit.RowIndent));
        p.Children.Add(_k.Toggle("Thought bubble", c.Thoughts, v => c.Thoughts = v));
        p.Children.Add(_k.Toggle("Squish when clicked", c.ClickReactions, v => c.ClickReactions = v));
        p.Children.Add(_k.Toggle("Mood follows CPU load", c.Moods, v => c.Moods = v));
        p.Children.Add(_k.Toggle("Peek over notifications that cover it", c.PeekOverPopups, v => c.PeekOverPopups = v));
        p.Children.Add(_k.Toggle("Get out of the way of fullscreen apps", c.AvoidFullscreen, v => c.AvoidFullscreen = v));
        p.Children.Add(_k.Toggle("Run when changing screens", c.RunBetweenScreens, v => c.RunBetweenScreens = v));

        p.Children.Add(_k.Section("kitten"));
        p.Children.Add(_k.Toggle("A tiny second cat that keeps this one company", c.Kitten.Enabled, v => c.Kitten.Enabled = v));
        p.Children.Add(_k.Row("Kitten size", _k.Slider(0.4, 1, c.Kitten.Scale, 0.05, v => $"{v:0.00}×", v => c.Kitten.Scale = v)));
        p.Children.Add(_k.Row("Leaps every (s)", _k.Range(c.Kitten.JumpEverySeconds, v => c.Kitten.JumpEverySeconds = v)));
        p.Children.Add(_k.Hint("Now and then it leaps over the big cat to its other side.", Kit.RowIndent));
    }

    private void LocalSendTab(StackPanel p)
    {
        var l = _cfg.Cat.LocalSend;
        p.Children.Add(_k.Section("menu", first: true));
        p.Children.Add(_k.Toggle("Click the cat for a LocalSend menu", l.Enabled, v => l.Enabled = v));
        p.Children.Add(_k.Hint("Drop files on the cat, or use [add] in the menu to pick a file or write a message, then click a device to send. " +
                               "Ctrl+click only pats the cat.", Kit.ToggleIndent));

        p.Children.Add(_k.Section("receiving"));
        p.Children.Add(_k.Toggle("Receive files on the cat", l.Receive, v => l.Receive = v));
        p.Children.Add(_k.Hint("Needs the menu above on, and the LocalSend app closed on this PC (both use the same port). " +
                               "Adds an inbound firewall rule for this program, the port and the local network only; " +
                               "it is removed when you turn this off.", Kit.ToggleIndent));
    }

    // --- updating --------------------------------------------------------------------------

    private static string? FindUpdater()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var file = Path.Combine(dir.FullName, "update.cmd");
            if (File.Exists(file)) return file;
        }
        return null;
    }

    private void Update(string updater)
    {
        try
        {
            File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "closing-for-update.txt"), "");
            // Through Explorer, so git and the build run without this process's admin rights.
            Process.Start("explorer.exe", $"\"{updater}\"");
        }
        catch (Exception ex)
        {
            Log.Error("Could not start the update", ex);
            MessageBox.Show(this, "Could not start the update (see overlay.log).", "Overlay settings");
            return;
        }
        Close(); // saves what's pending
        Application.Current.Shutdown();
    }

    private static string Percent(double v) => $"{v * 100:0}%";
}
