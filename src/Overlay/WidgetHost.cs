using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
using Overlay.Interop;
using Overlay.Config;
using Overlay.LocalSend;
using Overlay.Modes;
using Overlay.Sensors;
using Overlay.UI;

namespace Overlay;

/// <summary>
/// Wires config, sensors, windows (one widget and optionally one cat per selected monitor), tray
/// and mode switching together. Acts as the single <see cref="IWidgetSurface"/> for all windows.
/// </summary>
internal sealed class WidgetHost : IWidgetSurface, IDisposable
{
    private readonly ConfigStore _config;
    private readonly HardwareMonitorService _hardware = new();
    private readonly MetricsPresenter _presenter = new();
    private readonly List<MainWindow> _widgets = [];
    private readonly List<CatWindow> _cats = [];
    private readonly List<KittenWindow> _kittens = [];
    private readonly List<CatHitWindow> _catSpots = [];
    private CatMenuWindow? _catMenu;
    private LocalSendReceiver? _receiver;
    private int _firewallPort;
    private SensorPoller? _poller;
    private ExternalRowsSource? _external;
    private TrayIcon? _tray;
    private SettingsWindow? _settings;
    private ModeController? _modes;
    private string _widgetScreens = "", _catScreens = "";
    private string? _catHome;
    private const long ReturnHomeDelayMs = 60_000;
    private long _lastFullscreenFocus; // TickCount64 when a fullscreen app last had focus
    private long _singleReturnDelayMs = 2_500; // re-rolled within 2-3 s each time a fullscreen app has focus
    // Window events trigger placement checks immediately; the timer is only a safety net.
    private readonly DispatcherTimer _catPlacement = new() { Interval = TimeSpan.FromSeconds(2) };
    private WindowEvents? _windowEvents;
    private readonly DispatcherTimer _returnCheck = new(); // one-shot, for the single-screen return

    // Read by the poll thread; swapped atomically on the UI thread.
    private volatile IReadOnlySet<string> _activeMetrics = new HashSet<string>();
    private int _renderPending;

    public WidgetHost(ConfigStore config) => _config = config;

    public DisplayMode Mode { get; private set; } = DisplayMode.Desktop;

    private WidgetConfig Cfg => _config.Current;

    public void Start()
    {
        SyncWindows();

        _modes = new ModeController(this, new NullGameDetector(), Cfg.GameMode.Enabled && Cfg.WidgetWanted);

        if (Cfg.TrayIcon)
        {
            _tray = new TrayIcon(OpenSettings, OpenConfig, _config.Reload, DumpSensors, on => _modes.Preview = on, () => Application.Current.Shutdown());
            _tray.SetSkin(AppIcons.NameOf(Cfg.Cat));
        }

        var dispatcher = Application.Current.Dispatcher;
        _config.Changed += () => dispatcher.BeginInvoke(OnConfigChanged);
        _config.StartWatching();
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;

        _catPlacement.Tick += (_, _) => PlaceCat();
        _catPlacement.Start();
        _returnCheck.Tick += (_, _) => { _returnCheck.Stop(); PlaceCat(); };
        _windowEvents = new WindowEvents(TimeSpan.FromMilliseconds(50));
        _windowEvents.Changed += PlaceCat;

        _external = new ExternalRowsSource(() => (Cfg, _activeMetrics.Contains("external")));
        _external.Start();
        _poller = new SensorPoller(_hardware, () => (Cfg, _activeMetrics), OnSnapshot);
        _poller.Start();
    }

    /// <summary>
    /// Keeps a single cat off screens running a fullscreen app: home screen if it's free, else
    /// another free screen, else the secondary screen. With only one screen it runs off it instead.
    /// </summary>
    private void PlaceCat()
    {
        if (_cats.Count != 1 || _catHome is null) return;
        var cat = _cats[0];
        var screens = System.Windows.Forms.Screen.AllScreens;
        var bounds = screens.Select(s => s.Bounds).ToList();
        var busy = FullscreenWindows.Find(bounds);
        // It naps while you're focused on a game or video; switching to another app wakes it.
        bool focusedFullscreen = FullscreenWindows.IsForegroundFullscreen(bounds);
        if (focusedFullscreen)
        {
            _lastFullscreenFocus = Environment.TickCount64;
            _singleReturnDelayMs = Random.Shared.Next(2_000, 3_001);
        }
        cat.SetFullscreenActive(focusedFullscreen);

        if (!Cfg.Cat.AvoidFullscreen)
        {
            cat.MoveToScreen(_catHome);
            return;
        }

        // With one screen, a fullscreen app behind other windows isn't in the way; only the focused one is.
        bool single = screens.Length < 2;
        bool Free(System.Windows.Forms.Screen s) => single ? !focusedFullscreen : !busy.Contains(s.Bounds);

        var home = Screens.ByName(_catHome);
        var secondary = screens.FirstOrDefault(s => !s.Primary) ?? home;
        var target = Free(home) ? home
            : screens.FirstOrDefault(s => s.DeviceName != home.DeviceName && Free(s)) ?? (single ? null : secondary);

        if (target is null)
        {
            cat.RunAway();
            return;
        }

        // Having moved away for a game/video, it lingers a while after that loses focus before
        // heading home, so it doesn't dash back and forth when you briefly switch apps.
        // With one screen it's been out of sight, so it comes back sooner.
        bool goingHome = target.DeviceName == home.DeviceName && (cat.ScreenName != home.DeviceName || cat.IsAway);
        long wait = _lastFullscreenFocus + (single ? _singleReturnDelayMs : ReturnHomeDelayMs) - Environment.TickCount64;
        if (goingHome && wait > 0)
        {
            // The 2 s safety timer is too coarse for the short delay: check again right when it's up.
            if (single && !_returnCheck.IsEnabled)
            {
                _returnCheck.Interval = TimeSpan.FromMilliseconds(wait);
                _returnCheck.Start();
            }
            return;
        }

        cat.MoveToScreen(target.DeviceName);
    }

    public void ApplyMode(DisplayMode mode)
    {
        Mode = mode;
        foreach (var w in _widgets) w.ApplyMode(mode);
        foreach (var c in _cats) c.Pause(mode == DisplayMode.GameOverlay);
        RefreshActiveMetrics();
    }

    private void OnSnapshot(Snapshot snapshot)
    {
        // Never queue more than one render if the UI thread is busy.
        if (Interlocked.Exchange(ref _renderPending, 1) == 1) return;
        Application.Current.Dispatcher.BeginInvoke(() =>
        {
            Volatile.Write(ref _renderPending, 0);
            var rows = _presenter.Build(snapshot, ShownMetrics(), Cfg, _external?.Rows ?? []);
            foreach (var w in _widgets) w.Render(rows);
            foreach (var c in _cats) c.Update(snapshot);
        });
    }

    private void OnConfigChanged()
    {
        SyncWindows();
        foreach (var w in _widgets) w.ApplyConfig(Cfg);
        foreach (var c in _cats) c.ApplyConfig(Cfg.Cat, CatWindow.TintFor(Cfg));
        foreach (var k in _kittens) k.ApplyConfig(Cfg.Cat);
        _modes!.SetEnabled(Cfg.GameMode.Enabled && Cfg.WidgetWanted);
        _tray?.SetSkin(AppIcons.NameOf(Cfg.Cat));
        _settings?.SetSkin(Cfg.Cat.Dog, Cfg.Cat.Zeus);
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e) =>
        Application.Current.Dispatcher.BeginInvoke(() =>
        {
            // Monitor set or numbering may have changed: rebuild from scratch.
            _widgetScreens = _catScreens = "";
            SyncWindows();
        });

    /// <summary>Creates/closes windows so there is one per monitor the config asks for.</summary>
    private void SyncWindows()
    {
        var widgetScreens = Cfg.WidgetWanted ? Screens.Resolve(Cfg.Monitors) : [];
        var widgetKey = string.Join('|', widgetScreens);
        if (widgetKey != _widgetScreens)
        {
            _widgetScreens = widgetKey;
            foreach (var w in _widgets) w.Close();
            _widgets.Clear();
            var primary = System.Windows.Forms.Screen.PrimaryScreen!.DeviceName;
            var overlayHost = widgetScreens.Contains(primary) ? primary : widgetScreens.FirstOrDefault();
            foreach (var name in widgetScreens)
            {
                var w = new MainWindow(Cfg, name, hostsOverlay: name == overlayHost);
                w.Show();
                if (Mode != DisplayMode.Desktop) w.ApplyMode(Mode);
                _widgets.Add(w);
            }
        }

        var catScreens = Cfg.Cat.Enabled ? Screens.Resolve(Cfg.Cat.Monitors) : [];
        var catKey = string.Join('|', catScreens);
        if (catKey != _catScreens)
        {
            _catScreens = catKey;
            foreach (var c in _cats) c.Close();
            _cats.Clear();
            foreach (var name in catScreens)
            {
                var c = new CatWindow(Cfg.Cat, CatWindow.TintFor(Cfg), name);
                c.Show();
                if (Mode == DisplayMode.GameOverlay) c.Pause(true);
                _cats.Add(c);
            }
            _catHome = catScreens.Count == 1 ? catScreens[0] : null;
            PlaceCat();
        }

        SyncKittens();
        SyncCatMenu();
        RefreshActiveMetrics();
    }

    /// <summary>One kitten per cat when kittens are on, none otherwise.</summary>
    private void SyncKittens()
    {
        bool want = Cfg.Cat.Kitten.Enabled;
        bool matches = want
            ? _kittens.Count == _cats.Count && _kittens.Zip(_cats).All(p => p.First.Mom == p.Second)
            : _kittens.Count == 0;
        if (matches) return;
        foreach (var k in _kittens) k.Close();
        _kittens.Clear();
        if (!want) return;
        foreach (var c in _cats)
        {
            var k = new KittenWindow(c, Cfg.Cat);
            k.Show();
            _kittens.Add(k);
        }
    }

    /// <summary>A click and drop spot over each cat when the cat menu is on, none otherwise.</summary>
    private void SyncCatMenu()
    {
        bool want = Cfg.Cat.LocalSend.Enabled && _cats.Count > 0;
        // Cats are rebuilt when the monitors change; the spots follow the new ones.
        if (want && _catSpots.Select(s => s.Cat).SequenceEqual(_cats))
        {
            SyncReceiver(want);
            return;
        }
        foreach (var s in _catSpots) s.Close();
        _catSpots.Clear();
        _catMenu?.Hide();
        if (!want)
        {
            SyncReceiver(want);
            return;
        }
        if (_catMenu is null)
        {
            try
            {
                var identity = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "scats-overlay", "localsend.pfx");
                var client = new LocalSendClient(() => LocalSendApp.Alias, identity);
                _receiver = new LocalSendReceiver(client, () => LocalSendApp.ReceiveFolder);
                var tab = new LocalSendTab(client, _receiver, () => Cfg.Cat.LocalSend.Port);
                _catMenu = new CatMenuWindow([tab], () => Cfg);
                tab.Attention += () =>
                {
                    if (_cats.Count > 0) _catMenu.Announce(_cats[0], tab);
                };
            }
            catch (Exception ex)
            {
                Log.Error("Cat menu could not start", ex);
                return;
            }
        }
        foreach (var c in _cats)
        {
            var spot = new CatHitWindow(c, _catMenu.Toggle, cat =>
            {
                _catMenu.Hide();
                cat.ToggleParked();
            }, _catMenu.DropOn, (_, skin) => SetSkin(skin));
            spot.Show();
            _catSpots.Add(spot);
        }
        SyncReceiver(want);
    }

    /// <summary>The secret: typing a skin's name switches to it ("flash" the dog, "cat" back). Saved, so it stays.</summary>
    private void SetSkin(string skin)
    {
        bool zeus = skin == "zeus";
        bool dog = zeus || skin == "flash";
        if (dog == Cfg.Cat.Dog && zeus == Cfg.Cat.Zeus) return;
        var next = _config.CloneCurrent();
        next.Cat.Dog = dog;
        next.Cat.Zeus = zeus;
        _config.Save(next);
    }

    /// <summary>Receiving, and the firewall rule for it, follow the settings.</summary>
    private void SyncReceiver(bool menuOn)
    {
        if (_receiver is null) return;
        var cfg = Cfg.Cat.LocalSend;
        if (menuOn && cfg.Receive)
        {
            if (_firewallPort != cfg.Port) ReceiveFirewall.Allow(cfg.Port); // before listening, so Windows doesn't ask
            _firewallPort = cfg.Port;
            _receiver.Start(cfg.Port);
        }
        else if (_receiver.On)
        {
            _receiver.Stop();
            ReceiveFirewall.Remove();
            _firewallPort = 0;
        }
    }

    private IReadOnlyList<string> ShownMetrics() =>
        !Cfg.WidgetWanted ? [] : Mode == DisplayMode.Desktop ? Cfg.Metrics : Cfg.GameMode.Metrics;

    private void RefreshActiveMetrics()
    {
        var set = ShownMetrics().ToHashSet();
        if (_cats.Count > 0 && Cfg.Cat.Moods) set.Add("cpu"); // the cat's mood follows CPU load
        _activeMetrics = set;
    }

    private void OpenSettings()
    {
        if (_settings is null)
        {
            _settings = new SettingsWindow(_config, OpenConfig, () => _external?.Rows ?? []);
            _settings.Closed += (_, _) => _settings = null;
            _settings.Show();
        }
        if (_settings.WindowState == WindowState.Minimized) _settings.WindowState = WindowState.Normal;
        _settings.Activate();
    }

    private void OpenConfig()
    {
        try { Process.Start(new ProcessStartInfo(_config.FilePath) { UseShellExecute = true }); }
        catch
        {
            try { Process.Start("notepad.exe", $"\"{_config.FilePath}\""); }
            catch (Exception ex) { Log.Error("Could not open config", ex); }
        }
    }

    private void DumpSensors()
    {
        Task.Run(() =>
        {
            var path = Path.Combine(AppContext.BaseDirectory, "sensors.txt");
            try
            {
                File.WriteAllText(path, _hardware.Dump());
                Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            }
            catch (Exception ex) { Log.Error("Sensor dump failed", ex); }
        });
    }

    public void Dispose()
    {
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        _catPlacement.Stop();
        _returnCheck.Stop();
        _receiver?.Dispose();
        _windowEvents?.Dispose();
        _poller?.Dispose();
        _external?.Dispose();
        _modes?.Dispose();
        _tray?.Dispose();
        _hardware.Dispose();
        _config.Dispose();
    }
}
