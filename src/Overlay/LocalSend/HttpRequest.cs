using System.Globalization;
using System.IO;
using System.Text;

namespace Overlay.LocalSend;

/// <summary>
/// Just enough of HTTP/1.1 for one request per connection: the request line, the headers that frame
/// the body, and the body itself (by length or chunked), read as a stream.
/// </summary>
internal sealed class HttpRequest
{
    private readonly Dictionary<string, string> _query;

    private HttpRequest(string method, string path, Dictionary<string, string> query, Stream body)
    {
        Method = method;
        Path = path;
        _query = query;
        Body = body;
    }

    public string Method { get; }
    public string Path { get; }
    public Stream Body { get; }
    public string? Query(string name) => _query.GetValueOrDefault(name);

    public static async Task<HttpRequest?> ReadAsync(Stream stream, int maxHeader, CancellationToken cancel)
    {
        var reader = new Reader(stream);
        var first = (await reader.LineAsync(maxHeader, cancel))?.Split(' ');
        if (first is not { Length: 3 }) return null;

        long length = 0;
        bool chunked = false, expects = false;
        int used = 0;
        while (true)
        {
            var line = await reader.LineAsync(maxHeader, cancel);
            if (line is null || (used += line.Length) > maxHeader) return null;
            if (line.Length == 0) break;
            int colon = line.IndexOf(':');
            if (colon < 0) continue;
            var name = line[..colon].Trim();
            var value = line[(colon + 1)..].Trim();
            if (name.Equals("Content-Length", StringComparison.OrdinalIgnoreCase))
            {
                if (!long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out length)) return null;
            }
            else if (name.Equals("Transfer-Encoding", StringComparison.OrdinalIgnoreCase))
                chunked = value.Contains("chunked", StringComparison.OrdinalIgnoreCase);
            else if (name.Equals("Expect", StringComparison.OrdinalIgnoreCase))
                expects = true;
        }
        if (expects) await stream.WriteAsync("HTTP/1.1 100 Continue\r\n\r\n"u8.ToArray(), cancel);

        var target = first[1];
        int mark = target.IndexOf('?');
        var query = new Dictionary<string, string>();
        if (mark >= 0)
        {
            foreach (var pair in target[(mark + 1)..].Split('&'))
            {
                int equals = pair.IndexOf('=');
                if (equals > 0) query[pair[..equals]] = Uri.UnescapeDataString(pair[(equals + 1)..]);
            }
            target = target[..mark];
        }
        return new HttpRequest(first[0], target, query, new BodyStream(reader, length, chunked));
    }

    /// <summary>Reads lines and bytes from the connection through one buffer.</summary>
    private sealed class Reader(Stream stream)
    {
        private readonly byte[] _buffer = new byte[16 * 1024];
        private int _start, _end;

        private async ValueTask<bool> FillAsync(CancellationToken cancel)
        {
            if (_start < _end) return true;
            _start = 0;
            _end = await stream.ReadAsync(_buffer, cancel);
            return _end > 0;
        }

        public async Task<string?> LineAsync(int max, CancellationToken cancel)
        {
            var line = new StringBuilder();
            while (line.Length <= max && await FillAsync(cancel))
            {
                char c = (char)_buffer[_start++];
                if (c == '\n') return line.ToString().TrimEnd('\r');
                line.Append(c);
            }
            return null;
        }

        public async ValueTask<int> ReadAsync(Memory<byte> into, CancellationToken cancel)
        {
            if (!await FillAsync(cancel)) return 0;
            int n = Math.Min(into.Length, _end - _start);
            _buffer.AsMemory(_start, n).CopyTo(into);
            _start += n;
            return n;
        }
    }

    /// <summary>Ends where the body does; throws if the connection drops before that.</summary>
    private sealed class BodyStream(Reader reader, long length, bool chunked) : Stream
    {
        private long _left = chunked ? 0 : length;
        private bool _started, _ended;

        public override async ValueTask<int> ReadAsync(Memory<byte> into, CancellationToken cancel = default)
        {
            if (_ended || into.Length == 0) return 0;
            if (_left == 0)
            {
                if (!chunked) return 0;
                if (_started) await reader.LineAsync(16, cancel); // the CRLF after the previous chunk
                var size = (await reader.LineAsync(1024, cancel))?.Split(';')[0].Trim();
                if (!long.TryParse(size, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out _left) || _left < 0)
                    throw new IOException("bad chunk");
                _started = true;
                if (_left == 0)
                {
                    _ended = true;
                    return 0;
                }
            }
            int n = await reader.ReadAsync(into[..(int)Math.Min(into.Length, _left)], cancel);
            if (n == 0) throw new IOException("the connection dropped");
            _left -= n;
            return n;
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancel) =>
            ReadAsync(buffer.AsMemory(offset, count), cancel).AsTask();

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
