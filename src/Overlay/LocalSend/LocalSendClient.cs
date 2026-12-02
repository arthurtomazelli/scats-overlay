using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;

namespace Overlay.LocalSend;

/// <summary>A device that answered on the LocalSend port. <see cref="Fingerprint"/> is its certificate hash over https.</summary>
public sealed record LocalSendDevice(string Alias, string Type, string Model, string Address, int Port, bool Https, string Fingerprint);

public sealed class LocalSendException(string message) : Exception(message);

/// <summary>
/// The sending half of the LocalSend v2 protocol: finds devices on the local /24 networks and uploads
/// files to one. It only makes outgoing connections, so it needs no firewall rule; receiving is
/// <see cref="LocalSendReceiver"/>, which shares this one's identity.
/// </summary>
public sealed class LocalSendClient
{
    private const string Version = "2.1";
    private readonly Func<string> _alias;
    private readonly X509Certificate2 _identity;
    private readonly string _fingerprint;

    public LocalSendClient(Func<string> alias, string identityPath)
    {
        _alias = alias;
        _identity = LoadIdentity(identityPath);
        _fingerprint = Convert.ToHexString(SHA256.HashData(_identity.RawData));
    }

    internal X509Certificate2 Identity => _identity;

    /// <summary>Our own self-signed certificate, kept between runs so receivers can mark this sender as a favorite.</summary>
    private static X509Certificate2 LoadIdentity(string path)
    {
        try
        {
            if (File.Exists(path)) return new X509Certificate2(path);
        }
        catch (Exception ex) { Log.Error("LocalSend identity unreadable; making a new one", ex); }

        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=scats-overlay", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var made = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(10));
        var pfx = made.Export(X509ContentType.Pfx);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, pfx);
        }
        catch (Exception ex) { Log.Error("LocalSend identity not saved", ex); }
        return new X509Certificate2(pfx); // reloaded: Windows TLS can't use a purely in-memory key
    }

    /// <summary>
    /// A client for one device. Devices use self-signed certificates, so the check is that the
    /// certificate is still the one seen when it was discovered.
    /// </summary>
    private HttpClient Client(string? expectedFingerprint, Action<string>? seen = null)
    {
        var handler = new SocketsHttpHandler
        {
            UseProxy = false,
            AllowAutoRedirect = false,
            ConnectTimeout = TimeSpan.FromSeconds(3),
            SslOptions = new SslClientAuthenticationOptions
            {
                ClientCertificates = [_identity],
                LocalCertificateSelectionCallback = (_, _, _, _, _) => _identity,
                RemoteCertificateValidationCallback = (_, cert, _, _) =>
                {
                    if (cert is null) return false;
                    var hash = Convert.ToHexString(SHA256.HashData(cert.GetRawCertData()));
                    seen?.Invoke(hash);
                    return expectedFingerprint is null || hash.Equals(expectedFingerprint, StringComparison.OrdinalIgnoreCase);
                },
            },
        };
        return new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan, MaxResponseContentBufferSize = 64 * 1024 };
    }

    internal object Info(int port) => new
    {
        alias = _alias(),
        version = Version,
        deviceModel = "Windows",
        deviceType = "desktop",
        fingerprint = _fingerprint,
        port,
        protocol = "https",
        download = false,
    };

    private static StringContent Json(object value) =>
        new(JsonSerializer.Serialize(value), Encoding.UTF8, "application/json");

    private static Uri Url(LocalSendDevice d, string endpoint) =>
        new($"{(d.Https ? "https" : "http")}://{d.Address}:{d.Port}/api/localsend/v2/{endpoint}");

    // --- discovery --------------------------------------------------------------------------

    /// <summary>Asks every address of the local /24 networks; <paramref name="found"/> fires as each answers.</summary>
    public async Task ScanAsync(int port, Action<LocalSendDevice> found, CancellationToken cancel)
    {
        var (targets, own) = Neighbours();
        using var gate = new SemaphoreSlim(128);
        await Task.WhenAll(targets.Where(a => !own.Contains(a)).Select(async address =>
        {
            await gate.WaitAsync(cancel);
            try
            {
                if (!await IsOpen(address, port, cancel)) return;
                var device = await Register(address, port, https: true, cancel)
                             ?? await Register(address, port, https: false, cancel);
                if (device is not null) found(device);
            }
            finally { gate.Release(); }
        }));
    }

    private static (HashSet<string> Targets, HashSet<string> Own) Neighbours()
    {
        var targets = new HashSet<string>();
        var own = new HashSet<string>();
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.OperationalStatus != OperationalStatus.Up || nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
            foreach (var unicast in nic.GetIPProperties().UnicastAddresses)
            {
                var ip = unicast.Address;
                if (ip.AddressFamily != AddressFamily.InterNetwork) continue;
                var b = ip.GetAddressBytes();
                bool isPrivate = b[0] == 10 || (b[0] == 172 && b[1] is >= 16 and <= 31) || (b[0] == 192 && b[1] == 168);
                if (!isPrivate) continue;
                own.Add(ip.ToString());
                for (int host = 1; host < 255; host++) targets.Add($"{b[0]}.{b[1]}.{b[2]}.{host}");
            }
        }
        return (targets, own);
    }

    private static async Task<bool> IsOpen(string address, int port, CancellationToken cancel)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(700);
        using var tcp = new TcpClient();
        try
        {
            await tcp.ConnectAsync(IPAddress.Parse(address), port, timeout.Token);
            return true;
        }
        catch (Exception) when (!cancel.IsCancellationRequested) { return false; }
    }

    internal async Task<LocalSendDevice?> Register(string address, int port, bool https, CancellationToken cancel)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(3000);
        string? certificate = null;
        using var client = Client(null, hash => certificate = hash);
        var probe = new LocalSendDevice("", "", "", address, port, https, "");
        try
        {
            using var response = await client.PostAsync(Url(probe, "register"), Json(Info(port)), timeout.Token);
            if (!response.IsSuccessStatusCode) return null;
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(timeout.Token));
            string Text(string name) =>
                doc.RootElement.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
                    ? Clean(v.GetString()!) : "";
            var alias = Text("alias");
            if (alias.Length == 0) return null;
            var fingerprint = https ? certificate ?? "" : Text("fingerprint");
            if (fingerprint == _fingerprint) return null;
            return probe with { Alias = alias, Type = Text("deviceType"), Model = Text("deviceModel"), Fingerprint = fingerprint };
        }
        catch (Exception) when (!cancel.IsCancellationRequested) { return null; }
    }

    private static string Clean(string s) => new(s.Where(c => !char.IsControl(c)).Take(64).ToArray());

    // --- sending ----------------------------------------------------------------------------

    /// <summary>
    /// Sends the files, waiting for the other side to accept. No original timestamps are sent, so the
    /// receiver dates them with the time of transfer. Throws <see cref="LocalSendException"/> with a
    /// short reason when refused.
    /// </summary>
    public async Task SendAsync(LocalSendDevice device, IReadOnlyList<string> paths, int port,
        IProgress<double> progress, CancellationToken cancel)
    {
        var files = paths.Select(p => (Id: Guid.NewGuid().ToString(), Path: p, Info: new FileInfo(p))).ToList();
        long total = files.Sum(f => f.Info.Length), done = 0;
        using var client = Client(device.Https ? device.Fingerprint : null);

        var request = new
        {
            info = Info(port),
            files = files.ToDictionary(f => f.Id, f => new
            {
                id = f.Id,
                fileName = f.Info.Name,
                size = f.Info.Length,
                fileType = Mime(f.Info.Extension),
            }),
        };
        string? session = null;
        try
        {
            using var prepared = await client.PostAsync(Url(device, "prepare-upload"), Json(request), cancel);
            if (prepared.StatusCode == HttpStatusCode.NoContent) { progress.Report(1); return; }
            if (!prepared.IsSuccessStatusCode) throw new LocalSendException(Reason(prepared.StatusCode));
            using var doc = JsonDocument.Parse(await prepared.Content.ReadAsStringAsync(cancel));
            session = doc.RootElement.GetProperty("sessionId").GetString()!;
            var tokens = doc.RootElement.GetProperty("files");

            foreach (var file in files)
            {
                if (!tokens.TryGetProperty(file.Id, out var token)) { done += file.Info.Length; continue; }
                await using var stream = File.OpenRead(file.Path);
                var counted = new CountingStream(stream, n =>
                {
                    done += n;
                    progress.Report(total == 0 ? 1 : (double)done / total);
                });
                using var body = new StreamContent(counted, 128 * 1024);
                body.Headers.ContentLength = file.Info.Length;
                var query = $"upload?sessionId={Uri.EscapeDataString(session)}&fileId={Uri.EscapeDataString(file.Id)}" +
                            $"&token={Uri.EscapeDataString(token.GetString()!)}";
                using var uploaded = await client.PostAsync(Url(device, query), body, cancel);
                if (!uploaded.IsSuccessStatusCode) throw new LocalSendException(Reason(uploaded.StatusCode));
            }
            progress.Report(1);
        }
        catch (OperationCanceledException)
        {
            await TellCanceled(client, device, session);
            throw;
        }
    }

    /// <summary>Tells the receiver, so it doesn't stay waiting on a dead session.</summary>
    private static async Task TellCanceled(HttpClient client, LocalSendDevice device, string? session)
    {
        try
        {
            var query = session is null ? "cancel" : $"cancel?sessionId={Uri.EscapeDataString(session)}";
            using var quick = new CancellationTokenSource(2000);
            using var _ = await client.PostAsync(Url(device, query), null, quick.Token);
        }
        catch (Exception ex) { Log.Error("LocalSend cancel not delivered", ex); }
    }

    /// <summary>
    /// Sends a typed message the way the LocalSend app does: one text "file" whose content rides in
    /// "preview". A receiver that shows it right away answers "no content"; one that wants it uploaded
    /// like a file gets the text as the body.
    /// </summary>
    public async Task SendTextAsync(LocalSendDevice device, string text, int port,
        IProgress<double> progress, CancellationToken cancel)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        var id = Guid.NewGuid().ToString();
        using var client = Client(device.Https ? device.Fingerprint : null);

        var request = new
        {
            info = Info(port),
            files = new Dictionary<string, object>
            {
                [id] = new { id, fileName = id + ".txt", size = bytes.Length, fileType = "text/plain", preview = text },
            },
        };
        string? session = null;
        try
        {
            using var prepared = await client.PostAsync(Url(device, "prepare-upload"), Json(request), cancel);
            if (prepared.StatusCode == HttpStatusCode.NoContent) { progress.Report(1); return; }
            if (!prepared.IsSuccessStatusCode) throw new LocalSendException(Reason(prepared.StatusCode));
            using var doc = JsonDocument.Parse(await prepared.Content.ReadAsStringAsync(cancel));
            session = doc.RootElement.GetProperty("sessionId").GetString()!;
            if (doc.RootElement.GetProperty("files").TryGetProperty(id, out var token))
            {
                using var body = new ByteArrayContent(bytes);
                var query = $"upload?sessionId={Uri.EscapeDataString(session)}&fileId={Uri.EscapeDataString(id)}" +
                            $"&token={Uri.EscapeDataString(token.GetString()!)}";
                using var uploaded = await client.PostAsync(Url(device, query), body, cancel);
                if (!uploaded.IsSuccessStatusCode) throw new LocalSendException(Reason(uploaded.StatusCode));
            }
            progress.Report(1);
        }
        catch (OperationCanceledException)
        {
            await TellCanceled(client, device, session);
            throw;
        }
    }

    private static string Reason(HttpStatusCode code) => (int)code switch
    {
        401 => "asks for a PIN (not supported yet)",
        403 => "declined",
        409 => "busy with another transfer",
        429 => "too many requests",
        _ => $"error {(int)code}",
    };

    private static string Mime(string extension) => extension.ToLowerInvariant() switch
    {
        ".jpg" or ".jpeg" => "image/jpeg",
        ".png" => "image/png",
        ".gif" => "image/gif",
        ".webp" => "image/webp",
        ".heic" => "image/heic",
        ".mp4" => "video/mp4",
        ".mov" => "video/quicktime",
        ".mp3" => "audio/mpeg",
        ".pdf" => "application/pdf",
        ".txt" => "text/plain",
        ".zip" => "application/zip",
        _ => "application/octet-stream",
    };

    /// <summary>Passes a file through while reporting how much of it was read.</summary>
    private sealed class CountingStream(Stream inner, Action<int> read) : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => inner.Length;
        public override long Position { get => inner.Position; set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count)
        {
            int n = inner.Read(buffer, offset, count);
            read(n);
            return n;
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancel = default)
        {
            int n = await inner.ReadAsync(buffer, cancel);
            read(n);
            return n;
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancel) =>
            ReadAsync(buffer.AsMemory(offset, count), cancel).AsTask();

        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
