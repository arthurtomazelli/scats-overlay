using System.Net.Http;
using System.Text.Json;
using Overlay.Config;

namespace Overlay.Sensors;

/// <summary>One piece of an external row; <see cref="Hot"/> pieces get the accent color.</summary>
public sealed record ExternalPart(string Text, bool Hot);

/// <summary>
/// A row supplied by another program. <see cref="Spark"/> is a raw number for the history graph,
/// scaled by <see cref="SparkMax"/> or, without one, by the recent peak.
/// </summary>
public sealed record ExternalRow(
    string Id, string Label, ExternalPart? Value, IReadOnlyList<ExternalPart> Details, double? Spark, double? SparkMax,
    bool Child);

/// <summary>
/// Polls a JSON endpoint on this machine for extra rows. Only loopback http addresses are
/// accepted and the reply is size-capped: the overlay may be running elevated.
/// </summary>
public sealed class ExternalRowsSource : IDisposable
{
    private const int MaxBytes = 16 * 1024;
    private const int MaxRows = 16;
    private const int MaxDetails = 6;
    private const int MaxText = 40;

    private readonly Func<(WidgetConfig Config, bool Wanted)> _state;
    private readonly HttpClient _http = new(new SocketsHttpHandler { UseProxy = false, AllowAutoRedirect = false })
    {
        Timeout = TimeSpan.FromSeconds(1),
        MaxResponseContentBufferSize = MaxBytes,
    };
    private readonly CancellationTokenSource _cts = new();
    private volatile IReadOnlyList<ExternalRow> _rows = [];
    private Task? _loop;

    public ExternalRowsSource(Func<(WidgetConfig, bool)> state) => _state = state;

    /// <summary>The latest rows; empty while the endpoint is off or unreachable.</summary>
    public IReadOnlyList<ExternalRow> Rows => _rows;

    public void Start() => _loop = Task.Run(RunAsync);

    private async Task RunAsync()
    {
        var token = _cts.Token;
        while (!token.IsCancellationRequested)
        {
            var (config, wanted) = _state();
            IReadOnlyList<ExternalRow> rows = [];
            if (wanted && IsAllowed(config.External.Url, out var uri))
            {
                try { rows = Parse(await _http.GetByteArrayAsync(uri, token)); }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException
                                           or InvalidOperationException or KeyNotFoundException)
                {
                    // The other program isn't running or sent something odd: just hide the rows.
                }
            }
            _rows = rows;

            var seconds = Math.Clamp(config.External.IntervalSeconds, 1, 60);
            try { await Task.Delay(TimeSpan.FromSeconds(seconds), token); }
            catch (OperationCanceledException) { break; }
        }
    }

    private static bool IsAllowed(string? url, out Uri? uri) =>
        Uri.TryCreate(url, UriKind.Absolute, out uri) && uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback;

    private static IReadOnlyList<ExternalRow> Parse(byte[] json)
    {
        using var doc = JsonDocument.Parse(json);
        var rows = new List<ExternalRow>();
        var ids = new HashSet<string>();
        foreach (var item in doc.RootElement.GetProperty("rows").EnumerateArray())
        {
            if (rows.Count == MaxRows) break;
            var id = Text(item, "id");
            if (id.Length == 0 || !ids.Add(id)) continue;

            var details = new List<ExternalPart>();
            if (item.TryGetProperty("details", out var list) && list.ValueKind == JsonValueKind.Array)
            {
                foreach (var d in list.EnumerateArray().Take(MaxDetails))
                    details.Add(new(Text(d, "text"), Flag(d, "hot")));
            }
            var value = Text(item, "value");
            rows.Add(new ExternalRow(
                id, Text(item, "label"), value.Length > 0 ? new(value, Flag(item, "hot")) : null,
                details, Number(item, "spark"), Number(item, "sparkMax"), Flag(item, "child")));
        }
        return rows;
    }

    private static string Text(JsonElement e, string name)
    {
        if (!e.TryGetProperty(name, out var v) || v.ValueKind != JsonValueKind.String) return "";
        var s = new string(v.GetString()!.Where(c => !char.IsControl(c)).ToArray());
        return s.Length > MaxText ? s[..MaxText] : s;
    }

    private static bool Flag(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;

    private static double? Number(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number
        && v.TryGetDouble(out var d) && double.IsFinite(d) ? d : null;

    public void Dispose()
    {
        _cts.Cancel();
        try { _loop?.Wait(2000); } catch { }
        _http.Dispose();
        _cts.Dispose();
    }
}
