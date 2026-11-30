using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Overlay.LocalSend;
using static Overlay.UI.CatStyle;

namespace Overlay.UI;

/// <summary>
/// The LocalSend page of the cat's menu: this PC's state, what is being received, the files waiting
/// to be sent and a row per device found. Clicking a device sends the waiting files to it.
/// </summary>
internal sealed class LocalSendTab : ICatTab
{
    private sealed class Transfer
    {
        public required CancellationTokenSource Cancel { get; init; }
        public string Status = "waiting to be accepted…";
        public double Progress;
        public bool Done, Succeeded;
    }

    private readonly LocalSendClient _client;
    private readonly LocalSendReceiver _receiver;
    private readonly Func<int> _port;
    private (string, IncomingState)? _announced;
    private (string? Session, string? Text, bool Good) _messageNote;
    private (string? Session, double Offset) _messageScroll;
    private readonly StackPanel _view = new();
    private readonly List<string> _files = [];
    private readonly Dictionary<string, LocalSendDevice> _devices = [];
    private readonly Dictionary<string, Transfer> _transfers = [];
    private string _note = "";
    private bool _scanning;

    public LocalSendTab(LocalSendClient client, LocalSendReceiver receiver, Func<int> port)
    {
        _client = client;
        _receiver = receiver;
        _port = port;
        receiver.Changed += () => _view.Dispatcher.BeginInvoke(ReceiverChanged);
    }

    /// <summary>An offer arrived or ended: the menu should come up.</summary>
    public event Action? Attention;

    public string Title => "localsend";
    public bool Holds => _receiver.Current is { State: IncomingState.Asking };
    public FrameworkElement View => _view;
    private CatMenuWindow? Menu => Window.GetWindow(_view) as CatMenuWindow;

    public void Shown()
    {
        Build();
        _ = Scan();
    }

    private void ReceiverChanged()
    {
        var offer = _receiver.Current;
        if (offer is not null && offer.State is IncomingState.Asking or IncomingState.Done or IncomingState.Failed
            && _announced != (offer.Session, offer.State))
        {
            _announced = (offer.Session, offer.State);
            Attention?.Invoke();
        }
        if (Menu is { IsVisible: true }) Build();
    }

    public void Dropped(string[] paths)
    {
        Add(paths);
        Build();
    }

    private void Add(IEnumerable<string> paths)
    {
        _note = "";
        foreach (var path in paths)
        {
            if (Directory.Exists(path)) _note = "folders aren't supported yet";
            else if (File.Exists(path) && !_files.Contains(path, StringComparer.OrdinalIgnoreCase)) _files.Add(path);
        }
        // Finished results would be mistaken for the new files'.
        foreach (var key in _transfers.Where(t => t.Value.Done).Select(t => t.Key).ToList()) _transfers.Remove(key);
    }

    private void Pick()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Multiselect = true, Title = "Files to send" };
        var menu = Menu;
        if (menu is not null) menu.Pinned = true;
        try
        {
            if (dialog.ShowDialog(menu) == true) Add(dialog.FileNames);
        }
        finally
        {
            if (menu is not null)
            {
                menu.Pinned = false;
                menu.Activate();
            }
            Build();
        }
    }

    private async Task Scan()
    {
        if (_scanning) return;
        _scanning = true;
        var found = new HashSet<string>();
        Build();
        try
        {
            var dispatcher = _view.Dispatcher;
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            await Task.Run(() => _client.ScanAsync(_port(), device => dispatcher.BeginInvoke(() =>
            {
                var key = Key(device);
                found.Add(key);
                _devices[key] = device;
                Build();
            }), limit.Token));
            // Queued behind the last "found" callbacks, so the list of who answered is complete.
            await dispatcher.InvokeAsync(() =>
            {
                // Whoever didn't answer this time is gone, unless a transfer to it is under way.
                foreach (var key in _devices.Keys.Where(k => !found.Contains(k) && !_transfers.ContainsKey(k)).ToList())
                    _devices.Remove(key);
            });
        }
        catch (Exception ex) { Log.Error("LocalSend scan failed", ex); }
        finally
        {
            _scanning = false;
            Build();
        }
    }

    private static string Key(LocalSendDevice d) => d.Fingerprint.Length > 0 ? d.Fingerprint : d.Address;

    private async void Send(string key)
    {
        if (_transfers.TryGetValue(key, out var current) && !current.Done) return;
        if (_files.Count == 0) Pick();
        if (_files.Count == 0 || !_devices.TryGetValue(key, out var device)) return;

        var files = _files.ToList();
        var transfer = new Transfer { Cancel = new CancellationTokenSource() };
        _transfers[key] = transfer;
        Build();
        int shown = -1;
        var progress = new Progress<double>(value =>
        {
            if (transfer.Done) return;
            transfer.Progress = value;
            int percent = (int)(value * 100);
            if (percent == shown) return;
            shown = percent;
            transfer.Status = $"sending… {percent}%";
            Build();
        });
        try
        {
            await Task.Run(() => _client.SendAsync(device, files, _port(), progress, transfer.Cancel.Token));
            transfer.Status = files.Count == 1 ? "sent ✓" : $"{files.Count} files sent ✓";
            transfer.Succeeded = true;
        }
        catch (OperationCanceledException) { transfer.Status = "canceled"; }
        catch (LocalSendException ex) { transfer.Status = ex.Message; }
        catch (Exception ex)
        {
            Log.Error("LocalSend send failed", ex);
            transfer.Status = "failed (see overlay.log)";
        }
        transfer.Done = true;
        Build();
    }

    /// <summary>Redraws the whole page; it is a handful of elements.</summary>
    private void Build()
    {
        _view.Children.Clear();
        BuildState();
        if (_receiver.Current is { } offer) BuildIncoming(offer);

        _view.Children.Add(Section("send", ("add", Pick),
            _files.Count > 0 ? ("clear", () => { _files.Clear(); Build(); }) : null));
        if (_files.Count == 0) _view.Children.Add(Text("drop files on the cat", Dim));
        foreach (var path in _files.Take(5))
            _view.Children.Add(Row(Text(Path.GetFileName(path)), Button("x", () => { _files.Remove(path); Build(); })));
        if (_files.Count > 5) _view.Children.Add(Text($"and {_files.Count - 5} more", Dim));
        if (_note.Length > 0) _view.Children.Add(Text(_note, Accent));

        _view.Children.Add(Section("devices", (_scanning ? "searching" : "refresh", () => _ = Scan())));
        if (_devices.Count == 0)
            _view.Children.Add(Text(_scanning ? "sniffing around..." : "none. open LocalSend over there.", Dim));
        var list = new StackPanel();
        var ordered = _devices.OrderBy(d => d.Value.Alias).ToList();
        for (int i = 0; i < ordered.Count; i++)
            list.Children.Add(DeviceRow(ordered[i].Key, ordered[i].Value, last: i == ordered.Count - 1));
        _view.Children.Add(new ScrollViewer
        {
            MaxHeight = 220, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = list, Focusable = false,
        });
    }

    private void BuildState()
    {
        void Folder()
        {
            LocalSendApp.OpenReceiveFolder();
            Menu?.Hide();
        }

        bool wrong;
        string state;
        if (_receiver.On)
        {
            wrong = !_receiver.Listening;
            state = wrong ? "○ close the LocalSend app" : "● receiving";
        }
        else
        {
            wrong = !LocalSendApp.IsRunning;
            state = wrong ? "○ not receiving" : "● the app receives";
        }
        _view.Children.Add(Row(Text(LocalSendApp.Alias, size: 13), Button("folder", Folder)));
        var line = Text(state, wrong ? Accent : Dim);
        // The app can't start its server while the cat holds the port, so no shortcut to it then.
        if (!_receiver.On && LocalSendApp.IsInstalled)
            _view.Children.Add(Row(line, Button("open app", () => { LocalSendApp.Open(); Menu?.Hide(); })));
        else _view.Children.Add(line);
    }

    private void BuildIncoming(IncomingTransfer offer)
    {
        _view.Children.Add(Section("incoming"));
        var from = Text($"from {offer.Sender}", Ink, 13);
        from.Margin = new Thickness(0, 0, 0, 4);
        _view.Children.Add(from);
        if (offer.Message is { } message)
        {
            BuildMessage(offer, message);
            return;
        }

        // The files as branches under the sender, like the devices below.
        void Branch(string name, bool last, params UIElement[] right)
        {
            var branch = Text(last ? "└─ " : "├─ ", Dim);
            var row = Row(Text(name), right);
            DockPanel.SetDock(branch, Dock.Left);
            row.Children.Insert(0, branch);
            row.Margin = new Thickness(0, 2, 0, 2);
            _view.Children.Add(row);
        }

        UIElement Show(string path) => Button("show", () => { LocalSendApp.ShowInFolder(path); Menu?.Hide(); });

        var files = offer.Files;
        var saved = offer.Saved;
        bool done = offer.State == IncomingState.Done, ended = !offer.Busy;
        UIElement Ok() => Button("ok", _receiver.Dismiss);
        int count = done ? saved.Count : files.Count, shown = Math.Min(count, 5);
        for (int i = 0; i < shown; i++)
        {
            bool last = i == count - 1;
            // What can be done with a file sits beside its name, as in the send list.
            if (done) Branch(Path.GetFileName(saved[i]), last, count > 1 ? [Show(saved[i])] : [Show(saved[i]), Ok()]);
            else Branch(files[i].Name, last, ended && count == 1 ? Ok() : Text(Size(files[i].Size), Dim));
        }
        if (count > shown) _view.Children.Add(Text($"└─ and {count - shown} more ({Size(offer.Total)} in all)", Dim));

        if (offer.State == IncomingState.Receiving)
        {
            var bar = Text(Bar(offer.Progress), Info);
            bar.Margin = new Thickness(22, 8, 0, 0);
            _view.Children.Add(bar);
        }

        // What happened on the left, what can be done about it on the right, on one line.
        var buttons = new List<UIElement>();
        var status = "";
        switch (offer.State)
        {
            case IncomingState.Asking:
                // It can pop up under the mouse: a click already on its way doesn't answer.
                bool Ready() => DateTime.UtcNow - offer.Arrived > TimeSpan.FromMilliseconds(700);
                buttons.Add(Button("accept", () => { if (Ready()) offer.Accept(); }, Ink));
                buttons.Add(Button("decline", () => { if (Ready()) offer.Decline(); }));
                break;
            case IncomingState.Receiving:
                buttons.Add(Button("cancel", offer.Cancel));
                break;
            default:
                status = offer.State switch
                {
                    IncomingState.Done => "saved ✓",
                    IncomingState.Declined => "declined",
                    IncomingState.Canceled => "canceled",
                    _ => offer.Problem,
                };
                if (count != 1) buttons.Add(Ok()); // a lone file already has it beside its name
                break;
        }
        var result = Text(status, offer.State == IncomingState.Done ? Good : Accent);
        result.TextWrapping = TextWrapping.Wrap;
        result.Margin = new Thickness(22, 0, 0, 0); // under the file names, past their branch
        var actions = Row(result, [.. buttons]);
        // A result sits right under the file, as "sent" does under its device; bare buttons get room.
        actions.Margin = new Thickness(0, status.Length > 0 ? -2 : 10, 0, 0);
        _view.Children.Add(actions);
    }

    /// <summary>A received message: its text in a few scrolling lines, to copy or to keep as a file.</summary>
    private void BuildMessage(IncomingTransfer offer, string message)
    {
        // Control and invisible characters could disguise what the text says.
        var readable = new string(message.Take(4000).Where(c => c == '\n'
            || char.GetUnicodeCategory(c) is not (UnicodeCategory.Control or UnicodeCategory.Format)).ToArray());
        var text = Text(message.Length > 4000 ? readable + "..." : readable);
        text.TextWrapping = TextWrapping.Wrap;
        text.TextTrimming = TextTrimming.None;
        // The wheel scrolls (a Windows scrollbar would clash), one line a notch so the eye keeps up.
        const double line = 17;
        text.LineHeight = line;
        text.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
        var scroll = new ScrollViewer
        {
            MaxHeight = 6 * line, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Content = text, Focusable = false,
        };
        // A pixel or two left over from rounding isn't "more".
        const double slack = 3;
        var more = Text("▼ scroll for more", Dim, 11);
        more.Margin = new Thickness(21, 2, 0, 0);
        scroll.ScrollChanged += (_, _) =>
        {
            _messageScroll = (offer.Session, scroll.VerticalOffset);
            // Hidden, not collapsed, at the end: the buttons below stay where they are.
            more.Visibility = scroll.ScrollableHeight <= slack ? Visibility.Collapsed
                : scroll.VerticalOffset < scroll.ScrollableHeight - slack ? Visibility.Visible : Visibility.Hidden;
        };
        scroll.PreviewMouseWheel += (_, e) =>
        {
            e.Handled = true;
            double target = (Math.Round(scroll.VerticalOffset / line) - Math.Sign(e.Delta)) * line;
            if (target > scroll.ScrollableHeight - slack) target = scroll.ScrollableHeight;
            scroll.ScrollToVerticalOffset(Math.Max(0, target));
        };
        // The page is redrawn when anything changes; stay where the reading was.
        if (_messageScroll.Session == offer.Session) scroll.ScrollToVerticalOffset(_messageScroll.Offset);
        // The line stands where the list's branches have theirs, and the text where the names are.
        _view.Children.Add(new Border
        {
            BorderBrush = Dim, BorderThickness = new Thickness(1, 0, 0, 0),
            Margin = new Thickness(3, 0, 0, 0), Padding = new Thickness(17, 0, 0, 0),
            Child = scroll,
        });
        _view.Children.Add(more);

        var saved = offer.Saved;
        void Try(Action action, string done)
        {
            try
            {
                action();
                _messageNote = (offer.Session, done, true);
            }
            catch (Exception ex)
            {
                Log.Error("LocalSend message not " + done, ex);
                _messageNote = (offer.Session, "failed (see overlay.log)", false);
            }
            Build();
        }

        var buttons = new List<UIElement>
        {
            Button("copy", () => Try(() => Clipboard.SetDataObject(message, true), "copied ✓"), Ink),
            saved.Count == 0
                ? Button("save .txt", () => Try(() => _receiver.SaveMessage(offer), "saved ✓"))
                : Button("show", () => { LocalSendApp.ShowInFolder(saved[0]); Menu?.Hide(); }),
            Button("ok", _receiver.Dismiss),
        };
        var note = _messageNote.Session == offer.Session ? _messageNote : default;
        var result = Text(note.Text ?? "", note.Good ? Good : Accent);
        var actions = Row(result, [.. buttons]);
        actions.Margin = new Thickness(0, 8, 0, 0);
        _view.Children.Add(actions);
    }

    /// <summary>A device as a branch of the list, like the widget's grouped rows.</summary>
    private UIElement DeviceRow(string key, LocalSendDevice device, bool last)
    {
        var rows = new StackPanel();
        var name = Text(device.Alias, size: 13);
        var branch = Text(last ? "└─ " : "├─ ", Dim);
        var first = Row(name, Text("  " + (device.Model.Length > 0 ? device.Model : device.Type), Dim, 11));
        DockPanel.SetDock(branch, Dock.Left);
        first.Children.Insert(0, branch);
        rows.Children.Add(first);

        if (_transfers.TryGetValue(key, out var transfer))
        {
            var indent = new Thickness(22, 0, 0, 0);
            bool waiting = !transfer.Done && transfer.Progress == 0;
            var text = Text(transfer.Done || waiting ? transfer.Status : Bar(transfer.Progress),
                !transfer.Done ? Info : transfer.Succeeded ? Good : Accent);
            var status = transfer.Done ? Row(text) : Row(text, Button("cancel", transfer.Cancel.Cancel));
            status.Margin = indent;
            rows.Children.Add(status);
        }

        var row = new Border
        {
            Background = System.Windows.Media.Brushes.Transparent, Padding = new Thickness(0, 2, 0, 2),
            Cursor = Cursors.Hand, Child = rows,
            ToolTip = (_files.Count == 0 ? "Click to choose files and send" : "Click to send") + $" ({device.Address})",
        };
        row.MouseEnter += (_, _) => name.Foreground = Info;
        row.MouseLeave += (_, _) => name.Foreground = Ink;
        row.MouseLeftButtonUp += (_, _) => Send(key);
        return row;
    }
}
