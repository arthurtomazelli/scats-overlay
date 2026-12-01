using System.Globalization;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Overlay.LocalSend;

public enum IncomingState { Asking, Receiving, Done, Declined, Canceled, Failed }

/// <summary>One offer of files from another device, from the question to the saved files.</summary>
public sealed class IncomingTransfer
{
    internal sealed class Item
    {
        public required string Id { get; init; }
        public required string Name { get; init; }
        public required long Size { get; init; }
        public string Token { get; } = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        public bool Started, Finished;
        public string? Path; // where it is now, once it has arrived whole
    }

    internal readonly TaskCompletionSource<bool> Decision = new(TaskCreationOptions.RunContinuationsAsynchronously);
    internal readonly CancellationTokenSource Abort = new();
    internal readonly List<Item> Items = [];
    internal readonly List<string> SavedPaths = [];
    internal readonly object Gate = new();
    internal long Bytes, LastActivity = Environment.TickCount64;
    internal int Uploading, ShownPercent = -1;
    internal Action? Changed;

    public string Session { get; } = Guid.NewGuid().ToString();
    public required string Sender { get; init; }
    public required IPAddress Address { get; init; }
    public IncomingState State { get; internal set; } = IncomingState.Asking;
    public string Problem { get; internal set; } = "";
    public string Folder { get; internal set; } = "";
    /// <summary>A typed message rather than files: it comes whole with the offer, so nothing is uploaded.</summary>
    public string? Message { get; internal set; }
    public DateTime Arrived { get; } = DateTime.UtcNow;

    public IReadOnlyList<(string Name, long Size)> Files => Items.Select(i => (i.Name, i.Size)).ToList();
    public long Total => Items.Sum(i => i.Size);
    public double Progress => Total == 0 ? 1 : (double)Interlocked.Read(ref Bytes) / Total;
    public IReadOnlyList<string> Saved { get { lock (Gate) return SavedPaths.ToList(); } }
    public bool Busy => State is IncomingState.Asking or IncomingState.Receiving;

    /// <summary>Accepted but not to be kept yet: the files wait in a temporary folder until saved.</summary>
    public bool Held { get; internal set; }
    /// <summary>Where the file at this position of <see cref="Files"/> is, once it has arrived.</summary>
    public string? PathOf(int index) { lock (Gate) return Items[index].Path; }

    public void Accept(bool hold = false)
    {
        lock (Gate)
        {
            if (State == IncomingState.Asking) Held = hold;
        }
        Decision.TrySetResult(true);
    }
    public void Decline() => Decision.TrySetResult(false);
    public void Cancel() => Finish(IncomingState.Canceled);

    /// <summary>Moves to an end state, once: later reasons don't overwrite the first.</summary>
    internal void Finish(IncomingState state, string problem = "")
    {
        lock (Gate)
        {
            if (!Busy) return;
            State = state;
            Problem = problem;
        }
        Decision.TrySetResult(false);
        if (state != IncomingState.Done) Abort.Cancel();
        Changed?.Invoke();
    }
}

/// <summary>
/// The receiving half of the LocalSend v2 protocol: a small HTTPS server on the LocalSend port that
/// answers discovery and takes uploads. Nothing is written without the person accepting the offer,
/// and only devices on private addresses are listened to. Only one program can hold the port, so it
/// waits while the LocalSend app has it.
/// </summary>
public sealed class LocalSendReceiver : IDisposable
{
    private const int MaxHeader = 16 * 1024, MaxJson = 1024 * 1024, MaxFiles = 2000, MaxConnections = 24;
    private static readonly TimeSpan AskTimeout = TimeSpan.FromMinutes(3);
    private const long IdleLimitMs = 60_000;
    private static readonly IPAddress Group = IPAddress.Parse("224.0.0.167");

    /// <summary>Held files wait here; whatever is left over from before is thrown away on start.</summary>
    private static readonly string Holding = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "scats-overlay", "incoming");

    private readonly LocalSendClient _client;
    private readonly Func<string> _folder;
    private readonly object _gate = new();
    private CancellationTokenSource? _running;
    private int _port;

    public LocalSendReceiver(LocalSendClient client, Func<string> folder)
    {
        _client = client;
        _folder = folder;
        DeleteFolder(Holding);
    }

    /// <summary>Something below changed. Raised from worker threads.</summary>
    public event Action? Changed;

    /// <summary>Loopback only for trying it out on one machine, without any firewall rule.</summary>
    internal IPAddress BindTo { get; init; } = IPAddress.Any;
    public bool On => _running is not null;
    public bool Listening { get; private set; }
    /// <summary>The latest offer, kept after it ends until dismissed or replaced.</summary>
    public IncomingTransfer? Current { get; private set; }

    public void Start(int port)
    {
        if (_running is not null && _port == port) return;
        Stop();
        _port = port;
        _running = new CancellationTokenSource();
        var cancel = _running.Token;
        _ = Task.Run(() => Run(port, cancel));
    }

    public void Stop()
    {
        if (_running is null) return;
        _running.Cancel();
        _running = null;
        Listening = false;
        Current?.Finish(IncomingState.Canceled);
        Changed?.Invoke();
    }

    public void Dismiss()
    {
        IncomingTransfer? gone = null;
        lock (_gate)
        {
            if (Current is { Busy: false }) (gone, Current) = (Current, null);
        }
        Discard(gone);
        Changed?.Invoke();
    }

    /// <summary>Moves held files to the receive folder.</summary>
    public void SaveHeld(IncomingTransfer offer)
    {
        if (!offer.Held || offer.Busy) return;
        var folder = _folder();
        Directory.CreateDirectory(folder);
        var holding = offer.Folder;
        lock (offer.Gate)
        {
            offer.SavedPaths.Clear();
            foreach (var item in offer.Items)
            {
                if (item.Path is null) continue;
                // Already moved if an earlier try stopped half way.
                if (Path.GetDirectoryName(item.Path) == holding) item.Path = MoveToFree(item.Path, folder, item.Name);
                offer.SavedPaths.Add(item.Path);
            }
            offer.Folder = folder;
            offer.Held = false;
        }
        DeleteFolder(holding);
        Changed?.Invoke();
    }

    /// <summary>Held files nobody saved go away with their offer.</summary>
    private static void Discard(IncomingTransfer? offer)
    {
        if (offer is { Held: true, Folder.Length: > 0 }) DeleteFolder(offer.Folder);
    }

    private static void DeleteFolder(string folder)
    {
        try
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }
        catch (Exception ex) { Log.Error("Could not delete " + folder, ex); }
    }

    public void Dispose() => Stop();

    // --- who's around -----------------------------------------------------------------------

    /// <summary>A device made itself known (it just opened or looked around). Raised from worker threads.</summary>
    public event Action<LocalSendDevice>? Seen;

    private readonly Dictionary<IPAddress, long> _noticed = [];

    /// <summary>
    /// Asks a device that showed up who it is. Not again for a while: two cats would otherwise keep
    /// answering each other.
    /// </summary>
    private async Task Notice(IPAddress from, int port, bool https, CancellationToken cancel)
    {
        lock (_noticed)
        {
            long now = Environment.TickCount64;
            if (_noticed.TryGetValue(from, out var when) && now - when < 10_000) return;
            if (_noticed.Count > 256) _noticed.Clear();
            _noticed[from] = now;
        }
        try
        {
            if (await _client.Register(from.ToString(), port, https, cancel) is { } device) Seen?.Invoke(device);
        }
        catch (OperationCanceledException) { }
    }

    /// <summary>The port and protocol a device says it listens on.</summary>
    private static (int Port, bool Https) Reachable(JsonElement info, int fallback)
    {
        int port = info.TryGetProperty("port", out var p) && p.ValueKind == JsonValueKind.Number
            && p.TryGetInt32(out var value) && value is > 0 and < 65536 ? value : fallback;
        bool https = !info.TryGetProperty("protocol", out var protocol)
            || protocol.ValueKind != JsonValueKind.String || protocol.GetString() != "http";
        return (port, https);
    }

    private static async Task<byte[]?> ReadJson(HttpRequest request, CancellationToken cancel)
    {
        using var reading = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        reading.CancelAfter(15_000);
        using var buffer = new MemoryStream();
        var chunk = new byte[16 * 1024];
        int n;
        while ((n = await request.Body.ReadAsync(chunk, reading.Token)) > 0)
        {
            if (buffer.Length + n > MaxJson) return null;
            buffer.Write(chunk, 0, n);
        }
        return buffer.ToArray();
    }

    /// <summary>A device looking around asked who we are: that also tells us it is there.</summary>
    private async Task<(int, object?)> Registered(HttpRequest request, IPAddress from, int port, CancellationToken cancel)
    {
        if (await ReadJson(request, cancel) is { } json)
        {
            try
            {
                using var doc = JsonDocument.Parse(json);
                if (doc.RootElement.ValueKind == JsonValueKind.Object)
                {
                    var (theirPort, https) = Reachable(doc.RootElement, port);
                    _ = Notice(from, theirPort, https, cancel);
                }
            }
            catch (JsonException) { }
        }
        return (200, _client.Info(port));
    }

    // --- listening --------------------------------------------------------------------------

    private async Task Run(int port, CancellationToken cancel)
    {
        try
        {
            while (!cancel.IsCancellationRequested)
            {
                var listener = new TcpListener(BindTo, port) { ExclusiveAddressUse = true };
                try { listener.Start(); }
                catch (SocketException)
                {
                    // Taken, usually by the LocalSend app: try again once it may have closed.
                    await Task.Delay(3000, cancel);
                    continue;
                }
                try
                {
                    Listening = true;
                    Changed?.Invoke();
                    Log.Info($"LocalSend: receiving on port {port}");
                    if (!IPAddress.IsLoopback(BindTo)) _ = Discovery(port, cancel);
                    using var slots = new SemaphoreSlim(MaxConnections);
                    while (true)
                    {
                        var connection = await listener.AcceptTcpClientAsync(cancel);
                        if (!slots.Wait(0)) { connection.Dispose(); continue; }
                        _ = Serve(connection, port, cancel).ContinueWith(_ =>
                        {
                            try { slots.Release(); }
                            catch (ObjectDisposedException) { } // stopped meanwhile
                        }, TaskScheduler.Default);
                    }
                }
                finally { listener.Stop(); }
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Log.Error("LocalSend receiver stopped", ex); }
    }

    private static bool IsPrivate(IPAddress address)
    {
        var b = address.GetAddressBytes();
        return b.Length == 4 && (b[0] == 10 || (b[0] == 172 && b[1] is >= 16 and <= 31)
            || (b[0] == 192 && b[1] == 168) || (b[0] == 169 && b[1] == 254));
    }

    // --- one connection ---------------------------------------------------------------------

    private async Task Serve(TcpClient connection, int port, CancellationToken cancel)
    {
        using (connection)
        {
            try
            {
                if (connection.Client.RemoteEndPoint is not IPEndPoint remote || !(IsPrivate(remote.Address) || IPAddress.IsLoopback(BindTo))) return;
                await using var tls = new SslStream(connection.GetStream());
                using var opening = CancellationTokenSource.CreateLinkedTokenSource(cancel);
                opening.CancelAfter(10_000);
                await tls.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
                {
                    ServerCertificate = _client.Identity,
                    ClientCertificateRequired = false,
                }, opening.Token);

                var request = await HttpRequest.ReadAsync(tls, MaxHeader, opening.Token);
                if (request is null) return;
                var (status, body) = await Answer(request, tls, remote.Address, port, cancel);
                var payload = body is null ? [] : JsonSerializer.SerializeToUtf8Bytes(body);
                var head = $"HTTP/1.1 {status} {(status < 300 ? "OK" : "Error")}\r\nContent-Type: application/json\r\n" +
                           $"Content-Length: {payload.Length}\r\nConnection: close\r\n\r\n";
                using var closing = new CancellationTokenSource(10_000);
                await tls.WriteAsync(Encoding.ASCII.GetBytes(head), closing.Token);
                await tls.WriteAsync(payload, closing.Token);
                await tls.ShutdownAsync();
            }
            // Scanners and dropped phones do this all the time; not worth a log line.
            catch (Exception ex) when (ex is IOException or OperationCanceledException or System.Security.Authentication.AuthenticationException) { }
            catch (Exception ex) { Log.Error("LocalSend request failed", ex); }
        }
    }

    private async Task<(int Status, object? Body)> Answer(HttpRequest request, Stream stream, IPAddress from, int port,
        CancellationToken cancel)
    {
        const string api = "/api/localsend/";
        if (!request.Path.StartsWith(api, StringComparison.Ordinal)) return (404, null);
        var parts = request.Path[api.Length..].Split('/');
        if (parts.Length != 2) return (404, null);

        return (request.Method, parts[1]) switch
        {
            ("GET", "info") => (200, _client.Info(port)),
            ("POST", "register") => await Registered(request, from, port, cancel),
            ("POST", "prepare-upload") => await Offer(request, stream, from, cancel),
            ("POST", "upload") => await Upload(request, from, cancel),
            ("POST", "cancel") => CancelFrom(request, from),
            _ => (404, null),
        };
    }

    private (int, object?) CancelFrom(HttpRequest request, IPAddress from)
    {
        var current = Current;
        var session = request.Query("sessionId");
        if (current is not null && current.Address.Equals(from) && (session is null || session == current.Session))
            current.Finish(IncomingState.Canceled);
        return (200, null);
    }

    private async Task<(int, object?)> Offer(HttpRequest request, Stream stream, IPAddress from, CancellationToken cancel)
    {
        if (await ReadJson(request, cancel) is not { } json) return (413, null);

        IncomingTransfer offer;
        try { offer = Parse(json, from); }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or KeyNotFoundException or FormatException)
        {
            return (400, null);
        }

        IncomingTransfer? replaced;
        lock (_gate)
        {
            if (Current is { Busy: true }) return (409, null);
            (replaced, Current) = (Current, offer);
        }
        Discard(replaced);
        offer.Changed = () => Changed?.Invoke();
        if (offer.Message is not null)
        {
            // Only shown; copying or saving it is up to the person. "No content" tells the sender it arrived.
            offer.Finish(IncomingState.Done);
            return (204, null);
        }
        Changed?.Invoke();

        // The sender waits on this connection; if it closes, they gave up.
        using var gone = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        var hangUp = stream.ReadAsync(new byte[1], gone.Token).AsTask();
        var first = await Task.WhenAny(offer.Decision.Task, hangUp, Task.Delay(AskTimeout, gone.Token));
        gone.Cancel();
        if (first != offer.Decision.Task)
        {
            offer.Finish(IncomingState.Canceled);
            return (403, null);
        }
        if (!await offer.Decision.Task)
        {
            offer.Finish(IncomingState.Declined);
            return (403, null);
        }

        lock (offer.Gate)
        {
            if (offer.State != IncomingState.Asking) return (403, null);
            offer.State = IncomingState.Receiving;
            offer.Folder = offer.Held ? Path.Combine(Holding, offer.Session) : _folder();
            offer.LastActivity = Environment.TickCount64;
        }
        Changed?.Invoke();
        _ = Expire(offer, cancel);
        return (200, new { sessionId = offer.Session, files = offer.Items.ToDictionary(i => i.Id, i => i.Token) });
    }

    private static IncomingTransfer Parse(byte[] json, IPAddress from)
    {
        using var doc = JsonDocument.Parse(json);
        var info = doc.RootElement.GetProperty("info");
        var alias = Clean(info.GetProperty("alias").GetString() ?? "");
        var offer = new IncomingTransfer { Sender = alias.Length > 0 ? alias : from.ToString(), Address = from };
        foreach (var file in doc.RootElement.GetProperty("files").EnumerateObject())
        {
            long size = file.Value.GetProperty("size").GetInt64();
            if (size < 0 || offer.Items.Count >= MaxFiles) throw new FormatException();
            offer.Items.Add(new IncomingTransfer.Item
            {
                Id = file.Name,
                Name = SafeName(file.Value.GetProperty("fileName").GetString() ?? ""),
                Size = size,
            });
        }
        if (offer.Items.Count == 0) throw new FormatException();
        // LocalSend puts a message's text in "preview"; real files come without it.
        var only = doc.RootElement.GetProperty("files").EnumerateObject().First().Value;
        if (offer.Items.Count == 1 && only.TryGetProperty("preview", out var text) && text.ValueKind == JsonValueKind.String
            && only.TryGetProperty("fileType", out var type) && type.ValueKind == JsonValueKind.String
            && type.GetString()!.StartsWith("text", StringComparison.OrdinalIgnoreCase))
            offer.Message = text.GetString();
        return offer;
    }

    /// <summary>Ends a transfer whose sender stopped sending without saying so.</summary>
    private static async Task Expire(IncomingTransfer offer, CancellationToken cancel)
    {
        while (offer.State == IncomingState.Receiving && !cancel.IsCancellationRequested)
        {
            await Task.Delay(5000, CancellationToken.None);
            if (offer.Uploading == 0 && Environment.TickCount64 - offer.LastActivity > IdleLimitMs)
                offer.Finish(IncomingState.Failed, "the other side stopped sending");
        }
    }

    private async Task<(int, object?)> Upload(HttpRequest request, IPAddress from, CancellationToken cancel)
    {
        var offer = Current;
        if (offer is null || offer.State != IncomingState.Receiving || !offer.Address.Equals(from)
            || request.Query("sessionId") != offer.Session) return (403, null);
        var item = offer.Items.FirstOrDefault(i => i.Id == request.Query("fileId"));
        if (item is null || request.Query("token") != item.Token) return (403, null);
        lock (offer.Gate)
        {
            if (item.Started) return (409, null);
            item.Started = true;
            offer.Uploading++;
        }

        string? partial = null;
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancel, offer.Abort.Token);
        try
        {
            Directory.CreateDirectory(offer.Folder);
            partial = Path.Combine(offer.Folder, $"{Guid.NewGuid():N}.part");
            long written = 0;
            // CreateNew: never writes through something that is already there.
            await using (var file = new FileStream(partial, FileMode.CreateNew, FileAccess.Write, FileShare.None, 128 * 1024, true))
            {
                var chunk = new byte[128 * 1024];
                while (true)
                {
                    using var stalled = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
                    stalled.CancelAfter((int)IdleLimitMs);
                    int n = await request.Body.ReadAsync(chunk, stalled.Token);
                    if (n == 0) break;
                    written += n;
                    if (written > item.Size) throw new IOException("more data than announced");
                    await file.WriteAsync(chunk.AsMemory(0, n), stop.Token);
                    Interlocked.Add(ref offer.Bytes, n);
                    int percent = (int)(offer.Progress * 100);
                    if (percent != offer.ShownPercent)
                    {
                        offer.ShownPercent = percent;
                        Changed?.Invoke();
                    }
                }
            }
            if (written != item.Size) throw new IOException("the file arrived incomplete");

            lock (offer.Gate)
            {
                item.Path = MoveToFree(partial, offer.Folder, item.Name);
                offer.SavedPaths.Add(item.Path);
                partial = null;
                item.Finished = true;
            }
            if (offer.Items.All(i => i.Finished)) offer.Finish(IncomingState.Done);
            return (200, null);
        }
        catch (Exception ex)
        {
            if (!offer.Abort.IsCancellationRequested)
            {
                Log.Error("LocalSend receive failed", ex);
                offer.Finish(IncomingState.Failed, ex is IOException ? ex.Message : "failed (see overlay.log)");
            }
            return (500, null);
        }
        finally
        {
            if (partial is not null)
            {
                try { File.Delete(partial); }
                catch (Exception ex) { Log.Error("Could not delete " + partial, ex); }
            }
            lock (offer.Gate)
            {
                offer.Uploading--;
                offer.LastActivity = Environment.TickCount64;
            }
        }
    }

    /// <summary>Writes a received message as a text file, only when asked to.</summary>
    public void SaveMessage(IncomingTransfer offer)
    {
        if (offer.Message is not { } message || offer.Saved.Count > 0) return;
        var folder = _folder();
        Directory.CreateDirectory(folder);
        var partial = Path.Combine(folder, $"{Guid.NewGuid():N}.part");
        using (var file = new FileStream(partial, FileMode.CreateNew, FileAccess.Write))
            file.Write(Encoding.UTF8.GetBytes(message));
        var name = string.Join('-', $"message from {offer.Sender}".Split(' ', StringSplitOptions.RemoveEmptyEntries));
        var saved = MoveToFree(partial, folder, SafeName(name + ".txt"), hyphenated: true);
        lock (offer.Gate) offer.SavedPaths.Add(saved);
    }

    /// <summary>Gives the finished file its name, adding a number rather than replacing anything.</summary>
    private static string MoveToFree(string from, string folder, string name, bool hyphenated = false)
    {
        var stem = Path.GetFileNameWithoutExtension(name);
        var extension = Path.GetExtension(name);
        for (int i = 1; ; i++)
        {
            var target = Path.Combine(folder, i == 1 ? name : hyphenated ? $"{stem}-{i}{extension}" : $"{stem} ({i}){extension}");
            if (File.Exists(target) || Directory.Exists(target)) continue;
            File.Move(from, target);
            return target;
        }
    }

    /// <summary>
    /// A bare file name from whatever the sender called it: no folders, no characters Windows
    /// rejects, none that disguise the extension, no device names.
    /// </summary>
    private static string SafeName(string name)
    {
        var last = name.Replace('\\', '/').Split('/').Last();
        var invalid = Path.GetInvalidFileNameChars();
        var clean = new string(last.Where(c => !invalid.Contains(c)
            && char.GetUnicodeCategory(c) is not (UnicodeCategory.Control or UnicodeCategory.Format)).ToArray())
            .Trim().TrimEnd('.', ' ');
        if (clean.Length == 0) return "file";
        if (clean.Length > 180)
        {
            var extension = Path.GetExtension(clean);
            if (extension.Length > 20) extension = "";
            clean = clean[..(180 - extension.Length)] + extension;
        }
        var stem = clean.Split('.')[0].TrimEnd().ToUpperInvariant();
        bool device = stem is "CON" or "PRN" or "AUX" or "NUL"
            || (stem.Length == 4 && (stem.StartsWith("COM") || stem.StartsWith("LPT")) && char.IsDigit(stem[3]));
        return device ? "_" + clean : clean;
    }

    private static string Clean(string s) => new(s.Where(c =>
        char.GetUnicodeCategory(c) is not (UnicodeCategory.Control or UnicodeCategory.Format)).Take(64).ToArray());

    // --- discovery --------------------------------------------------------------------------

    /// <summary>
    /// Other devices announce themselves by multicast when they look around; answering is what makes
    /// this PC show up on them. Also announces itself once on start.
    /// </summary>
    private async Task Discovery(int port, CancellationToken cancel)
    {
        try
        {
            using var udp = new UdpClient(AddressFamily.InterNetwork);
            udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            udp.Client.Bind(new IPEndPoint(IPAddress.Any, port));
            var own = NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                .SelectMany(n => n.GetIPProperties().UnicastAddresses)
                .Select(a => a.Address).Where(IsPrivate).ToList();
            foreach (var address in own)
            {
                try
                {
                    udp.JoinMulticastGroup(Group, address);
                    await Announce(udp, address, port, asking: true, cancel);
                }
                catch (SocketException ex) { Log.Error($"LocalSend: no multicast on {address}", ex); }
            }

            var answered = new Dictionary<IPAddress, long>();
            while (!cancel.IsCancellationRequested)
            {
                var packet = await udp.ReceiveAsync(cancel);
                var from = packet.RemoteEndPoint.Address;
                if (!IsPrivate(from) || own.Contains(from)) continue;
                try
                {
                    using var doc = JsonDocument.Parse(packet.Buffer);
                    var root = doc.RootElement;
                    bool Flag(string name) => root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
                    if (!Flag("announce") && !Flag("announcement")) continue;
                    if (answered.TryGetValue(from, out var when) && Environment.TickCount64 - when < 2000) continue;
                    if (answered.Count > 256) answered.Clear();
                    answered[from] = Environment.TickCount64;

                    var (theirPort, https) = Reachable(root, port);
                    _ = Notice(from, theirPort, https, cancel);
                    foreach (var address in own) await Announce(udp, address, port, asking: false, cancel);
                }
                catch (Exception ex) when (ex is JsonException or InvalidOperationException or SocketException) { }
            }
        }
        catch (OperationCanceledException) { }
        // Without it, devices still find this PC by asking each address.
        catch (Exception ex) { Log.Error("LocalSend discovery stopped", ex); }
    }

    private async Task Announce(UdpClient udp, IPAddress from, int port, bool asking, CancellationToken cancel)
    {
        var info = JsonSerializer.SerializeToNode(_client.Info(port))!.AsObject();
        info["announce"] = asking;
        info["announcement"] = asking;
        udp.Client.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastInterface, from.GetAddressBytes());
        var bytes = Encoding.UTF8.GetBytes(info.ToJsonString());
        await udp.SendAsync(bytes, new IPEndPoint(Group, port), cancel);
    }
}
