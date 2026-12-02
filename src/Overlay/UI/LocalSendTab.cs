using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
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
    private (string? Session, string? Text, bool Good) _outcome;
    private (string? Session, double Offset) _messageScroll;
    private (string? Session, int Index) _copyPending;
    private readonly StackPanel _view = new();
    private readonly List<string> _files = [];
    private readonly Dictionary<string, LocalSendDevice> _devices = [];
    private readonly Dictionary<string, Transfer> _transfers = [];
    private string _note = "";
    // What [add] is up to: asking file or text, or the text being typed. A typed message waits in
    // _text, like picked files wait in _files; it is one or the other.
    private bool _adding, _editing;
    private string? _text;
    private string _draft = "";
    private bool _scanning, _searching; // _searching: a scan someone is waiting on, so it says so
    private HashSet<string>? _found;     // who has answered the scan under way
    private readonly DispatcherTimer _again = new() { Interval = TimeSpan.FromSeconds(4) };

    public LocalSendTab(LocalSendClient client, LocalSendReceiver receiver, Func<int> port)
    {
        _client = client;
        _receiver = receiver;
        _port = port;
        receiver.Changed += () => _view.Dispatcher.BeginInvoke(ReceiverChanged);
        receiver.Seen += device => _view.Dispatcher.BeginInvoke(() => Found(device));
        // While the menu is up it keeps looking, so a phone that opens later just appears.
        _again.Tick += (_, _) =>
        {
            if (Menu is { IsVisible: true }) _ = Scan(quiet: true);
            else _again.Stop();
        };
    }

    /// <summary>An offer arrived or ended: the menu should come up.</summary>
    public event Action? Attention;

    public string Title => "localsend";
    public string Caption => "LocalSend";
    public bool Holds => _receiver.Current is { State: IncomingState.Asking };
    public FrameworkElement View => _view;
    private CatMenuWindow? Menu => Window.GetWindow(_view) as CatMenuWindow;

    public void Shown()
    {
        Build();
        _ = Scan();
        _again.Start();
    }

    private void Found(LocalSendDevice device)
    {
        var key = Key(device);
        _found?.Add(key);
        if (_devices.TryGetValue(key, out var known) && known == device) return;
        _devices[key] = device;
        if (Menu is { IsVisible: true }) Build();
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
        if (offer is not null && _copyPending.Session == offer.Session && offer.PathOf(_copyPending.Index) is { } path)
        {
            _copyPending = default;
            Try(offer, () => ClipboardImage.Set(path), "copied ✓");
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
        _adding = false;
        _text = null;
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

    private async Task Scan(bool quiet = false)
    {
        if (!quiet)
        {
            _searching = true;
            Build();
        }
        if (_scanning) return;
        _scanning = true;
        var found = _found = [];
        try
        {
            var dispatcher = _view.Dispatcher;
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            await Task.Run(() => _client.ScanAsync(_port(), device => dispatcher.BeginInvoke(() => Found(device)), limit.Token));
            // Queued behind the last "found" callbacks, so the list of who answered is complete.
            await dispatcher.InvokeAsync(() =>
            {
                // Whoever didn't answer this time is gone, unless a transfer to it is under way.
                var gone = _devices.Keys.Where(k => !found.Contains(k) && !_transfers.ContainsKey(k)).ToList();
                foreach (var key in gone) _devices.Remove(key);
                if (gone.Count > 0 && !_searching) Build();
            });
        }
        catch (Exception ex) { Log.Error("LocalSend scan failed", ex); }
        finally
        {
            _scanning = false;
            _found = null;
            // A quiet scan redraws only when the list changes, so nothing jumps under the mouse.
            if (_searching)
            {
                _searching = false;
                Build();
            }
        }
    }

    private static string Key(LocalSendDevice d) => d.Fingerprint.Length > 0 ? d.Fingerprint : d.Address;

    private async void Send(string key)
    {
        if (_transfers.TryGetValue(key, out var current) && !current.Done) return;
        _adding = false;
        if (_editing) Confirm(); // a message being typed goes with the click
        if (_files.Count == 0 && _text is null) Pick();
        if ((_files.Count == 0 && _text is null) || !_devices.TryGetValue(key, out var device)) return;

        var files = _files.ToList();
        var text = _text;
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
            await Task.Run(() => text is not null
                ? _client.SendTextAsync(device, text, _port(), progress, transfer.Cancel.Token)
                : _client.SendAsync(device, files, _port(), progress, transfer.Cancel.Token));
            transfer.Status = text is not null || files.Count == 1 ? "sent ✓" : $"{files.Count} files sent ✓";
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
        if (!transfer.Succeeded) return; // what went wrong stays to be read
        await Task.Delay(TimeSpan.FromSeconds(30));
        // Unless a newer transfer to the same device has taken its place.
        if (_transfers.TryGetValue(key, out var shownNow) && shownNow == transfer)
        {
            _transfers.Remove(key);
            Build();
        }
    }

    private void ClearWaiting()
    {
        _files.Clear();
        _text = null;
        _draft = "";
        _adding = _editing = false;
        Build();
    }

    /// <summary>The small box [add] opens: a file, or a message typed here.</summary>
    private UIElement AddPopup()
    {
        var choices = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        choices.Children.Add(Button("file", () => { _adding = false; Pick(); }, Ink));
        choices.Children.Add(Button("text", () => { _adding = false; _editing = true; Build(); }, Ink));
        choices.Children.Add(Button("cancel", () => { _adding = false; Build(); }));
        var content = new StackPanel();
        content.Children.Add(Text("send a…", Dim));
        content.Children.Add(choices);
        return Frame(content);
    }

    /// <summary>The message being typed. Enter starts a new line; Ctrl+Enter adds it; Esc drops it.</summary>
    private UIElement Editor()
    {
        var box = new TextBox
        {
            Text = _draft, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MaxLength = 5000,
            MinHeight = 3 * 17 + 8, MaxHeight = 7 * 17 + 8, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            FontFamily = Font, FontSize = 12, Padding = new Thickness(4), BorderThickness = new Thickness(1),
            Foreground = Ink, CaretBrush = Ink, BorderBrush = Line, SelectionBrush = Info,
            Background = Xp ? System.Windows.Media.Brushes.White : System.Windows.Media.Brushes.Transparent,
            Margin = new Thickness(0, 6, 0, 0),
        };
        SpellCheck.SetIsEnabled(box, false);
        box.TextChanged += (_, _) => _draft = box.Text;
        box.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == System.Windows.Input.Key.Escape) { e.Handled = true; _editing = false; Build(); }
            else if (e.Key == System.Windows.Input.Key.Enter && Keyboard.Modifiers == ModifierKeys.Control) { e.Handled = true; Confirm(); Build(); }
        };
        box.Loaded += (_, _) =>
        {
            Keyboard.Focus(box);
            box.CaretIndex = box.Text.Length;
        };

        var hint = Text("ctrl+enter adds it", Dim, 11);
        var actions = Row(hint, Button("cancel", () => { _editing = false; Build(); }), Button("add", () => { Confirm(); Build(); }, Ink));
        actions.Margin = new Thickness(0, 8, 0, 0);
        var content = new StackPanel();
        content.Children.Add(Text("message", Dim));
        content.Children.Add(box);
        content.Children.Add(actions);
        return Frame(content);
    }

    /// <summary>Puts the typed text in line to be sent, in place of any picked files; an empty one is just dropped.</summary>
    private void Confirm()
    {
        _editing = false;
        if (_draft.Trim().Length == 0) return;
        _text = _draft;
        _files.Clear();
        _note = "";
        // Finished results would be mistaken for the new message's.
        foreach (var key in _transfers.Where(t => t.Value.Done).Select(t => t.Key).ToList()) _transfers.Remove(key);
    }

    /// <summary>A frame that sets a popup apart from the page: the pixel line, or the XP list box.</summary>
    private static UIElement Frame(UIElement content)
    {
        if (Xp) return XpSkin.Box(new Border { Padding = new Thickness(6), Child = content });
        return new Border
        {
            BorderBrush = Line, BorderThickness = new Thickness(1), Padding = new Thickness(10, 8, 10, 10),
            Margin = new Thickness(0, 0, 0, 4), Child = content,
        };
    }

    /// <summary>Redraws the whole page; it is a handful of elements.</summary>
    private void Build()
    {
        _view.Children.Clear();
        BuildState();
        if (_receiver.Current is { } offer) BuildIncoming(offer);

        bool waiting = _files.Count > 0 || _text is not null;
        _view.Children.Add(Section("send", ("add", () => { _adding = !_adding; _editing = false; Build(); }),
            waiting ? ("clear", ClearWaiting) : null));
        if (_adding) _view.Children.Add(AddPopup());
        else if (_editing) _view.Children.Add(Editor());
        else if (_text is { } message)
        {
            var oneLine = string.Join(" ", message.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)).Trim();
            _view.Children.Add(ListRow(Row(Text($"“{oneLine}”"),
                Button("edit", () => { _draft = message; _editing = true; Build(); }),
                Remove(() => { _text = null; Build(); }))));
        }
        else if (_files.Count == 0) _view.Children.Add(Text("drop files on the cat", Dim));
        if (_files.Count > 0)
        {
            var picked = List(_view);
            foreach (var path in _files.Take(5))
                picked.Children.Add(ListRow(Row(Text(Path.GetFileName(path)), Remove(() => { _files.Remove(path); Build(); }))));
            if (_files.Count > 5) picked.Children.Add(Text($"and {_files.Count - 5} more", Dim));
        }
        if (_note.Length > 0) _view.Children.Add(Text(_note, Accent));

        _view.Children.Add(Section("devices", (_searching ? "searching" : "refresh", () => _ = Scan())));
        if (_devices.Count == 0)
            _view.Children.Add(Text(_searching ? "sniffing around..." : "none. open LocalSend over there.", Dim));
        var list = new StackPanel();
        var ordered = _devices.OrderBy(d => d.Value.Alias).ToList();
        for (int i = 0; i < ordered.Count; i++)
            list.Children.Add(DeviceRow(ordered[i].Key, ordered[i].Value, last: i == ordered.Count - 1));
        var devices = new ScrollViewer
        {
            MaxHeight = 220, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = list, Focusable = false,
        };
        // With the XP skin an empty box would only be noise.
        if (!Xp) _view.Children.Add(devices);
        else if (_devices.Count > 0) _view.Children.Add(XpSkin.SelectionBox(devices));
    }

    /// <summary>With the XP skin, rows are one height whether or not a button sits in them.</summary>
    private static T ListRow<T>(T row) where T : FrameworkElement
    {
        if (Xp) row.MinHeight = XpSkin.RowHeight;
        return row;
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
        var alias = Text(LocalSendApp.Alias, size: 13);
        if (Xp) alias.FontWeight = FontWeights.Bold;
        _view.Children.Add(Row(alias, Button("folder", Folder)));
        var line = Text(state, wrong ? Accent : Dim);
        // The app can't start its server while the cat holds the port, so no shortcut to it then.
        if (!_receiver.On && LocalSendApp.IsInstalled)
        {
            var shortcut = Row(line, Button("open app", () => { LocalSendApp.Open(); Menu?.Hide(); }));
            if (Xp) shortcut.Margin = new Thickness(0, 6, 0, 0);
            _view.Children.Add(shortcut);
        }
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

        // The files as branches under the sender, like the devices below; with the XP skin, a list box.
        Panel? listed = null;
        void Branch(string name, bool last, params UIElement[] right)
        {
            listed ??= List(_view);
            if (Xp)
            {
                listed.Children.Add(ListRow(Row(Text(name), right)));
                return;
            }
            var branch = Text(last ? "└─ " : "├─ ", Dim);
            var row = Row(Text(name), right);
            DockPanel.SetDock(branch, Dock.Left);
            row.Children.Insert(0, branch);
            row.Margin = new Thickness(0, 2, 0, 2);
            listed.Children.Add(row);
        }

        var files = offer.Files;
        var saved = offer.Saved;
        bool asking = offer.State == IncomingState.Asking, done = offer.State == IncomingState.Done, ended = !offer.Busy;
        bool alone = files.Count == 1, held = offer.Held;
        // It can pop up under the mouse: a click already on its way doesn't answer.
        bool Ready() => DateTime.UtcNow - offer.Arrived > TimeSpan.FromMilliseconds(700);

        UIElement Ok() => Button("ok", _receiver.Dismiss);
        UIElement Show(string path) => Button("show", () => { LocalSendApp.ShowInFolder(path); Menu?.Hide(); });
        UIElement Save() => Button(alone ? "save" : "save all",
            () => Try(offer, () => _receiver.SaveHeld(offer), "saved ✓"), Ink);
        UIElement Copy(int index) => Button("copy", () =>
        {
            if (offer.PathOf(index) is { } path) Try(offer, () => ClipboardImage.Set(path), "copied ✓");
            else if (Ready())
            {
                // Not here yet: take it without saving, and copy when it lands.
                _copyPending = (offer.Session, index);
                offer.Accept(hold: true);
            }
        }, Ink);

        int shown = Math.Min(files.Count, 8);
        // With the XP skin a lone file's buttons stay under its box, where they were while it asked.
        var under = new List<UIElement>();
        for (int i = 0; i < shown; i++)
        {
            var path = offer.PathOf(i);
            bool picture = ClipboardImage.IsPicture(files[i].Name);
            // What can be done with a file sits beside its name, as in the send list.
            var right = new List<UIElement>();
            if (picture && (path is not null || (asking && !alone))) right.Add(Copy(i));
            if (ended && path is not null)
            {
                if (!held) right.Add(Show(path));
                else if (alone) right.Add(Save());
            }
            if (ended && alone) right.Add(Ok());
            if (Xp && alone)
            {
                under.AddRange(right);
                right.Clear();
            }
            if (right.Count == 0 && !done) right.Add(Text(Size(files[i].Size), Dim));
            Branch(path is null ? files[i].Name : Path.GetFileName(path), i == files.Count - 1, [.. right]);
        }
        if (files.Count > shown)
            (listed ?? _view).Children.Add(Text($"{(Xp ? "" : "└─ ")}and {files.Count - shown} more ({Size(offer.Total)} in all)", Dim));

        if (offer.State == IncomingState.Receiving)
        {
            var bar = Progress(offer.Progress, Info);
            bar.Margin = Xp ? new Thickness(0, 8, 0, 0) : new Thickness(22, 8, 0, 0);
            _view.Children.Add(bar);
        }

        // What happened on the left, what can be done about it on the right, on one line.
        var buttons = new List<UIElement>();
        var status = "";
        bool good = false;
        switch (offer.State)
        {
            case IncomingState.Asking:
                bool picture = alone && ClipboardImage.IsPicture(files[0].Name);
                if (picture) buttons.Add(Copy(0));
                buttons.Add(Button(!alone ? "save all" : picture ? "save" : "accept", () => { if (Ready()) offer.Accept(); }, Ink));
                buttons.Add(Button("decline", () => { if (Ready()) offer.Decline(); }));
                break;
            case IncomingState.Receiving:
                // The XP bar carries no number of its own.
                if (Xp) (status, good) = ($"receiving… {(int)(offer.Progress * 100)}%", true);
                buttons.Add(Button("cancel", offer.Cancel));
                break;
            default:
                status = offer.State switch
                {
                    IncomingState.Done => held ? "not saved" : "saved ✓",
                    IncomingState.Declined => "declined",
                    IncomingState.Canceled => "canceled",
                    _ => offer.Problem,
                };
                good = done && !held;
                if (_outcome.Session == offer.Session) (status, good) = (_outcome.Text!, _outcome.Good);
                // A lone file already has these beside its name.
                if (!alone && held && saved.Count > 0) buttons.Add(Save());
                if (!alone) buttons.Add(Ok());
                break;
        }
        buttons.InsertRange(0, under);
        var result = Text(status, good ? Good : Accent);
        result.TextWrapping = TextWrapping.Wrap;
        var actions = Row(result, [.. buttons]);
        result.Margin = new Thickness(Xp ? 0 : 22, 0, 8, 0); // under the file names, past their branch
        // A result sits right under the file, as "sent" does under its device; bare buttons get room.
        actions.Margin = new Thickness(0, Xp ? 6 : status.Length > 0 ? -2 : 10, 0, 0);
        _view.Children.Add(actions);
    }

    /// <summary>Does something with what arrived and says how it went.</summary>
    private void Try(IncomingTransfer offer, Action action, string done)
    {
        try
        {
            action();
            _outcome = (offer.Session, done, true);
        }
        catch (Exception ex)
        {
            Log.Error("LocalSend: not " + done, ex);
            _outcome = (offer.Session, "failed (see overlay.log)", false);
        }
        Build();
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
        more.Margin = new Thickness(Xp ? XpSkin.Inset : 21, 2, 0, 0);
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
        _view.Children.Add(Xp ? XpSkin.Box(scroll) : new Border
        {
            BorderBrush = Dim, BorderThickness = new Thickness(1, 0, 0, 0),
            Margin = new Thickness(3, 0, 0, 0), Padding = new Thickness(17, 0, 0, 0),
            Child = scroll,
        });
        _view.Children.Add(more);

        var saved = offer.Saved;
        var buttons = new List<UIElement>
        {
            Button("copy", () => Try(offer, () => Clipboard.SetDataObject(message, true), "copied ✓"), Ink),
            saved.Count == 0
                ? Button("save .txt", () => Try(offer, () => _receiver.SaveMessage(offer), "saved ✓"))
                : Button("show", () => { LocalSendApp.ShowInFolder(saved[0]); Menu?.Hide(); }),
            Button("ok", _receiver.Dismiss),
        };
        var note = _outcome.Session == offer.Session ? _outcome : default;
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
        var model = Text("  " + (device.Model.Length > 0 ? device.Model : device.Type), Dim, 11);
        var first = Row(name, model);
        if (!Xp)
        {
            DockPanel.SetDock(branch, Dock.Left);
            first.Children.Insert(0, branch);
        }
        rows.Children.Add(ListRow(first));
        // What turns white when the XP skin highlights the row.
        var lit = new List<TextBlock> { name, model };

        if (_transfers.TryGetValue(key, out var transfer))
        {
            var indent = new Thickness(Xp ? 0 : 22, 0, 0, 0);
            bool waiting = !transfer.Done && transfer.Progress == 0;
            bool bar = !transfer.Done && !waiting;
            // With the XP skin the bar has a line of its own, above the words and the button.
            if (Xp && bar) rows.Children.Add(XpSkin.Progress(transfer.Progress));
            var text = Text(!bar || Xp ? transfer.Status : Bar(transfer.Progress),
                !transfer.Done ? Info : transfer.Succeeded ? Good : Accent);
            lit.Add(text);
            var status = transfer.Done ? Row(text) : Row(text, Button("cancel", transfer.Cancel.Cancel));
            status.Margin = Xp && !transfer.Done ? new Thickness(0, 4, 0, 2) : indent;
            rows.Children.Add(ListRow(status));
        }

        var row = new Border
        {
            Background = System.Windows.Media.Brushes.Transparent, Padding = Xp ? default : new Thickness(0, 2, 0, 2),
            Cursor = Cursors.Hand, Child = rows,
            ToolTip = (_files.Count == 0 && _text is null ? "Click to choose files and send" : "Click to send") + $" ({device.Address})",
        };
        if (Xp) XpSkin.Highlight(row, lit);
        else
        {
            row.MouseEnter += (_, _) => name.Foreground = Info;
            row.MouseLeave += (_, _) => name.Foreground = Ink;
        }
        row.MouseLeftButtonUp += (_, _) => Send(key);
        return row;
    }
}
