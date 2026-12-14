using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace LoopDPI.Core;

/// <summary>
/// Minimal LAN file server with byte-range (206) support, so the PS5
/// downloader can resume/segment. Raw sockets: no admin URL reservation.
/// Serves one file (/pkg) or a set of files (/pkg/{id}).
/// Reports served bytes for progress bars.
/// </summary>
/// <summary>One library row for the console browser catalog (PKG only).</summary>
public sealed class CatalogEntry
{
    public string Id { get; init; } = "";
    public string Title { get; init; } = "";
    public string TitleId { get; init; } = "";
    public string Version { get; init; } = "";
    public long Size { get; init; }
    public string SizeText { get; init; } = "";
    public string Role { get; init; } = "Game"; // Game | Patch | DLC | Image
    public string FamilyKey { get; init; } = "";
    public string Platform { get; init; } = "";
    public string Format { get; init; } = "pkg"; // pkg | exfat | ffpfsc | ffpkg
    public string File { get; init; } = ""; // basename for copy-to-console
    public bool HasIcon { get; init; }
}

/// <summary>
/// Seekable byte source for direct (no-copy) serving, e.g. an Android
/// SAF document served via dup'd fd + lseek. OpenAt must return a
/// stream positioned at offset, independent per call (thread-safe).
/// </summary>
public interface IRangeSource
{
    long Length { get; }
    Stream OpenAt(long offset);
}

public sealed class RangeFileServer : IDisposable
{
    private readonly TcpListener _listener;
    private readonly IReadOnlyDictionary<string, string> _files;
    private readonly ConcurrentDictionary<string, IRangeSource> _sources = new();
    private readonly long _singleSize;
    private CancellationTokenSource? _cts;
    private long _served;
    private readonly ConcurrentDictionary<string, long> _servedById = new();
    private readonly ConcurrentDictionary<string, byte> _revoked = new();
    private readonly ConcurrentDictionary<string, byte[]> _icons = new();

    public int Port { get; }
    public long Served => Interlocked.Read(ref _served);
    /// <summary>Bytes served for one registered id (per-file progress).</summary>
    public long ServedFor(string id)
    {
        long v = _servedById.TryGetValue(id, out var x) ? x : 0;
        if (_pieces.TryGetValue(id, out var list))
            foreach (var p in list)
                if (_servedById.TryGetValue(p, out var y))
                    v += y;
        return v;
    }
    /// <summary>
    /// Stop serving one id (404 from now on). The console's in-flight
    /// download of it errors out instead of continuing silently.
    /// </summary>
    public void Revoke(string id)
    {
        _revoked[id] = 0;
        if (_pieces.TryGetValue(id, out var list))
            foreach (var p in list) _revoked[p] = 0;
    }
    /// <summary>Serve the id again (undo Revoke, e.g. for resume).</summary>
    public void Unrevoke(string id)
    {
        _revoked.TryRemove(id, out _);
        if (_pieces.TryGetValue(id, out var list))
            foreach (var p in list) _revoked.TryRemove(p, out _);
    }
    /// <summary>Zero the per-file served counter (fresh push of the same id).</summary>
    public void ResetServed(string id)
    {
        _servedById[id] = 0;
        if (_pieces.TryGetValue(id, out var list))
            foreach (var p in list) _servedById[p] = 0;
    }
    /// <summary>
    /// Per-write copy buffer. 256KB default: 16 parallel receiver segments
    /// share a small heap (4MB buffers OOM phones). Desktop overrides to 1MB.
    /// </summary>
    public int CopyBufferSize { get; set; } = 256 * 1024;
    public event Action<long, long>? Progress;
    public event Action<string>? FileRequested;

    public RangeFileServer(string filePath, int port = 9898)
        : this(new Dictionary<string, string> { ["pkg"] = filePath }, port)
    {
        _singleSize = new FileInfo(filePath).Length;
    }

    public RangeFileServer(IReadOnlyDictionary<string, string> files, int port = 9898)
    {
        _files = files;
        Port = port;
        _listener = new TcpListener(IPAddress.Any, port);
    }

    public long FileSize => _singleSize;
    public string UrlFor(string host) => $"http://{host}:{Port}/pkg";
    public string UrlFor(string host, string id) => $"http://{host}:{Port}/pkg/{Uri.EscapeDataString(id)}";
    /// <summary>Serve one game's in-memory cover PNG to the console installer UI.</summary>
    public void RegisterIcon(string id, byte[] png) => _icons[id] = png;
    public string IconUrlFor(string host, string id) => $"http://{host}:{Port}/icon/{Uri.EscapeDataString(id)}";
    /// <summary>Library rows served at GET /catalog (set by Publish library).</summary>
    public Func<IReadOnlyList<CatalogEntry>>? CatalogProvider { get; set; }
    public string CatalogUrlFor(string host) => $"http://{host}:{Port}/catalog";
    /// <summary>Phone-friendly remote UI (same share session as /catalog).</summary>
    public string RemoteUrlFor(string host) => $"http://{host}:{Port}/";
    /// <summary>Console IP used by /api/remote/* install/copy proxies.</summary>
    public string? ConsoleIp { get; set; }
    /// <summary>PC LAN IP embedded in package URLs the console will fetch.</summary>
    public string? PcHost { get; set; }
    /// <summary>True while the desktop "Share" toggle is on.</summary>
    public bool Shared { get; set; }
    /// <summary>PS4 GoldHEN JSON manifests (/json/{id}.json). Keyed by id.</summary>
    private readonly ConcurrentDictionary<string, byte[]> _manifests = new();
    public void RegisterManifest(string id, string json) =>
        _manifests[id] = Encoding.UTF8.GetBytes(json);
    /// <summary>Serve id from a seekable source instead of a file (direct mode).</summary>
    public void RegisterSource(string id, IRangeSource source) => _sources[id] = source;
    public void UnregisterSource(string id) => _sources.TryRemove(id, out _);
    /// <summary>Piece id for the i-th split of a multi-piece manifest.</summary>
    public static string PieceId(string id, int i) => $"{id}.p{i}";
    public string ManifestUrlFor(string host, string id) =>
        $"http://{host}:{Port}/json/{Uri.EscapeDataString(id)}.json";
    /// <summary>Optional sink for every HTTP request line (diagnostics).</summary>
    public Action<string>? RequestLog { get; set; }

    private readonly ConcurrentDictionary<string, List<string>> _pieces = new();

    /// <summary>
    /// Split one file into count parallel pieces for BGFT (multi-connection
    /// download). Piece i is served at /pkg/{id}.p{i} covering its byte
    /// range; progress/revoke counters follow the parent id automatically.
    /// </summary>
    public void RegisterPieces(string id, string path, int count)
    {
        UnregisterPieces(id);
        count = Math.Clamp(count, 1, 16);
        long size = new FileInfo(path).Length;
        var list = new List<string>(count);
        for (int i = 0; i < count; i++)
        {
            long start = size * i / count;
            long end = size * (i + 1) / count;
            string pid = PieceId(id, i);
            _sources[pid] = new SliceSource(path, start, end - start);
            list.Add(pid);
        }
        _pieces[id] = list;
    }

    /// <summary>Drop all piece slices of an id (re-push registers fresh).</summary>
    public void UnregisterPieces(string id)
    {
        if (_pieces.TryRemove(id, out var list))
            foreach (var p in list) _sources.TryRemove(p, out _);
    }

    private sealed class SliceSource : IRangeSource
    {
        private readonly string _path;
        private readonly long _base;
        public SliceSource(string path, long offset, long length)
        {
            _path = path;
            _base = offset;
            Length = length;
        }
        public long Length { get; }
        public Stream OpenAt(long offset) => OpenFileAt(_path, _base + offset);
    }

    public void Start()
    {
        _cts = new CancellationTokenSource();
        _listener.Start(32);
        Task.Run(() => AcceptLoop(_cts.Token));
    }

    /// <summary>Total bytes across all registered files and sources (queue progress).</summary>
    public long TotalBytes()
    {
        long total = 0;
        foreach (var f in _files.Values)
        {
            try
            {
                total += new FileInfo(f).Length;
            }
            catch
            {
            }
        }
        foreach (var s in _sources.Values)
        {
            try
            {
                total += s.Length;
            }
            catch
            {
            }
        }
        return total;
    }

    private static FileStream OpenFileAt(string path, long start)
    {
        var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4 * 1024 * 1024, FileOptions.SequentialScan);
        fs.Seek(start, SeekOrigin.Begin);
        return fs;
    }

    private async Task AcceptLoop(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            TcpClient cl;
            try
            {
                cl = await _listener.AcceptTcpClientAsync(ct);
            }
            catch
            {
                return;
            }
            _ = Task.Run(() => Handle(cl, ct));
        }
    }

    private int _active;
    /// <summary>Live request count (pile-up detector for the app log).</summary>
    public int ActiveRequests => _active;
    private sealed class ActiveGuard : IDisposable
    {
        private readonly RangeFileServer _s;
        public ActiveGuard(RangeFileServer s) { _s = s; Interlocked.Increment(ref _s._active); }
        public void Dispose() { Interlocked.Decrement(ref _s._active); }
    }

    private async Task Handle(TcpClient cl, CancellationToken ct)
    {
        using var _guard = new ActiveGuard(this);
        // Bulk-send tuning: big kernel send buffer so the PS5 can pull at
        // line rate instead of a few MB/s (same class of fix as zftpd's).
        try
        {
            cl.SendBufferSize = 4 * 1024 * 1024;
            cl.NoDelay = false;
        }
        catch
        {
        }
        using (cl)
        using (var ns = cl.GetStream())
        {
            var req = new byte[16384];
            var sb = new StringBuilder();
            int handled = 0;
        ReadNext:
            sb.Clear();
            try
            {
                int n;
                while (!sb.ToString().Contains("\r\n\r\n"))
                {
                    n = await ns.ReadAsync(req, ct);
                    if (n == 0)
                        return;
                    sb.Append(Encoding.ASCII.GetString(req, 0, n));
                    if (sb.Length > 32768)
                        return;
                }
            }
            catch
            {
                return;
            }

            string rawReq = sb.ToString();
            int hdrEnd = rawReq.IndexOf("\r\n\r\n", StringComparison.Ordinal);
            if (hdrEnd < 0)
                return;
            string header = rawReq[..hdrEnd];
            string bodyAlready = rawReq[(hdrEnd + 4)..];
            string first = header[..header.IndexOf("\r\n")];
            // GET/HEAD /pkg or /pkg/{id} (Sony appends ?product=..&.., ignored)
            var reqParts = first.Split(' ');
            string method = reqParts.Length > 0 ? reqParts[0].ToUpperInvariant() : "";
            string rawTarget = reqParts.Length > 1 ? reqParts[1] : "";
            string noQuery = rawTarget.Split('?')[0];
            string clientIp = "unknown";
            try { clientIp = (cl.Client.RemoteEndPoint as IPEndPoint)?.Address.ToString() ?? "unknown"; } catch { }
            string connHdr = "", httpVer = "", hostHdr = "";
            int contentLength = 0;
            try
            {
                var fp = first.Split(' ');
                if (fp.Length > 2) httpVer = fp[2];
                foreach (var line in header.Split("\r\n"))
                {
                    if (line.StartsWith("Connection:", StringComparison.OrdinalIgnoreCase))
                        connHdr = line[11..].Trim();
                    else if (line.StartsWith("Host:", StringComparison.OrdinalIgnoreCase))
                        hostHdr = line[5..].Trim();
                    else if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
                        int.TryParse(line[15..].Trim(), out contentLength);
                }
            }
            catch { }
            void Log(string status) { try { RequestLog?.Invoke($"{clientIp} {method} {noQuery} -> {status} [a={ActiveRequests}]"); } catch { } }
            Log($"in {httpVer} conn={connHdr}");
            // Phone remote UI: CORS preflight + JSON control APIs.
            if (method == "OPTIONS" && noQuery.StartsWith("/api/remote", StringComparison.OrdinalIgnoreCase))
            {
                await WriteRaw(ns,
                    "HTTP/1.1 204 No Content\r\nAccess-Control-Allow-Origin: *\r\nAccess-Control-Allow-Methods: GET, POST, OPTIONS\r\nAccess-Control-Allow-Headers: Content-Type\r\nContent-Length: 0\r\nConnection: close\r\n\r\n", ct);
                return;
            }
            if (method == "POST" && noQuery.StartsWith("/api/remote/", StringComparison.OrdinalIgnoreCase))
            {
                string body = await ReadBodyAsync(ns, bodyAlready, contentLength, ct);
                await HandleRemotePost(ns, noQuery, body, hostHdr, ct);
                return;
            }
            if (method != "GET" && method != "HEAD")
            {
                await WriteRaw(ns, "HTTP/1.1 405 Method Not Allowed\r\nContent-Length: 0\r\nConnection: close\r\n\r\n", ct);
                return;
            }
            bool isHead = method == "HEAD";
            // Honor client keep-alive (the console asks for it on every
            // request): the hot /pkg path loops back for the next request
            // instead of forcing a reconnect per 16MB chunk.
            bool wantKeep = connHdr.Equals("keep-alive", StringComparison.OrdinalIgnoreCase)
                || (httpVer.Equals("HTTP/1.1", StringComparison.OrdinalIgnoreCase)
                    && !connHdr.Equals("close", StringComparison.OrdinalIgnoreCase));
            string connTail = "\r\n\r\n";
            string connOut = (wantKeep ? "Connection: keep-alive" : "Connection: close") + connTail;
            // Mobile remote UI (and bare /).
            if (noQuery.Equals("/", StringComparison.OrdinalIgnoreCase) ||
                noQuery.Equals("/remote", StringComparison.OrdinalIgnoreCase) ||
                noQuery.Equals("/index.html", StringComparison.OrdinalIgnoreCase))
            {
                var hb = Encoding.UTF8.GetBytes(RemoteUiHtml.Page);
                Log("remote-ui 200");
                await WriteRaw(ns, $"HTTP/1.1 200 OK\r\nContent-Type: text/html; charset=utf-8\r\nCache-Control: no-store\r\nAccess-Control-Allow-Origin: *\r\nContent-Length: {hb.Length}\r\nConnection: close\r\n\r\n", ct);
                if (!isHead)
                {
                    try { await ns.WriteAsync(hb, ct); } catch { }
                }
                return;
            }
            if (noQuery.Equals("/api/remote/config", StringComparison.OrdinalIgnoreCase))
            {
                await WriteJson(ns, RemoteConfigJson(hostHdr), ct);
                return;
            }
            if (noQuery.Equals("/api/remote/status", StringComparison.OrdinalIgnoreCase))
            {
                await WriteJson(ns, await RemoteStatusJsonAsync(), ct);
                return;
            }
            // /catalog: JSON library for the console browser (PKG only).
            if (noQuery.Equals("/catalog", StringComparison.OrdinalIgnoreCase))
            {
                string json = "[]";
                try
                {
                    var rows = CatalogProvider?.Invoke();
                    if (rows != null)
                    {
                        var sb2 = new StringBuilder("[");
                        bool firstRow = true;
                        foreach (var r in rows)
                        {
                            if (!firstRow)
                                sb2.Append(',');
                            firstRow = false;
                            sb2.Append("{\"id\":\"").Append(JsonEscape(r.Id)).Append('"');
                            sb2.Append(",\"title\":\"").Append(JsonEscape(r.Title)).Append('"');
                            sb2.Append(",\"titleId\":\"").Append(JsonEscape(r.TitleId)).Append('"');
                            sb2.Append(",\"version\":\"").Append(JsonEscape(r.Version)).Append('"');
                            sb2.Append(",\"size\":").Append(r.Size);
                            sb2.Append(",\"sizeText\":\"").Append(JsonEscape(r.SizeText)).Append('"');
                            sb2.Append(",\"role\":\"").Append(JsonEscape(r.Role)).Append('"');
                            sb2.Append(",\"familyKey\":\"").Append(JsonEscape(r.FamilyKey)).Append('"');
                            sb2.Append(",\"platform\":\"").Append(JsonEscape(r.Platform)).Append('"');
                            sb2.Append(",\"format\":\"").Append(JsonEscape(r.Format)).Append('"');
                            sb2.Append(",\"file\":\"").Append(JsonEscape(r.File)).Append('"');
                            sb2.Append(",\"hasIcon\":").Append(r.HasIcon ? "true" : "false");
                            sb2.Append('}');
                        }
                        sb2.Append(']');
                        json = sb2.ToString();
                    }
                }
                catch
                {
                }
                var jb = Encoding.UTF8.GetBytes(json);
                await WriteRaw(ns, $"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nAccess-Control-Allow-Origin: *\r\nContent-Length: {jb.Length}\r\n" + connOut + "", ct);
                if (!isHead)
                {
                    try
                    {
                        await ns.WriteAsync(jb, ct);
                    }
                    catch
                    {
                    }
                }
                return;
            }
            // /icon/{id}: small in-memory cover PNG for the console installer UI.
            if (noQuery.StartsWith("/icon/", StringComparison.OrdinalIgnoreCase))
            {
                string iconId = Uri.UnescapeDataString(noQuery["/icon/".Length..]);
                if (!_icons.TryGetValue(iconId, out var png) || png.Length == 0 ||
                    _revoked.ContainsKey(iconId))
                {
                    Log($"icon 404 ({iconId})");
                    await WriteRaw(ns, "HTTP/1.1 404 Not Found\r\nContent-Length: 9\r\n" + connOut + "not found", ct);
                    return;
                }
                FileRequested?.Invoke(iconId);
                Log($"icon 200 ({iconId}, {png.Length} bytes)");
                await WriteRaw(ns, $"HTTP/1.1 200 OK\r\nContent-Type: image/png\r\nAccess-Control-Allow-Origin: *\r\nContent-Length: {png.Length}\r\nAccept-Ranges: bytes\r\n" + connOut + "", ct);
                if (!isHead)
                {
                    try
                    {
                        await ns.WriteAsync(png, ct);
                    }
                    catch
                    {
                    }
                }
                return;
            }
            // /json/{id}.json: PS4 GoldHEN PKG manifest (pieces list).
            if (noQuery.StartsWith("/json/", StringComparison.OrdinalIgnoreCase) &&
                noQuery.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            {
                string mid = Uri.UnescapeDataString(noQuery["/json/".Length..^".json".Length]);
                if (_manifests.TryGetValue(mid, out var mjson) && mjson.Length > 0)
                {
                    Log("manifest 200");
                    await WriteRaw(ns, $"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: {mjson.Length}\r\n" + connOut + "", ct);
                    if (!isHead)
                    {
                        try { await ns.WriteAsync(mjson, ct); } catch { }
                    }
                    return;
                }
                Log("manifest 404");
                await WriteRaw(ns, "HTTP/1.1 404 Not Found\r\nContent-Length: 9\r\n" + connOut + "not found", ct);
                return;
            }
            string id = "pkg";
            if (noQuery.StartsWith("/pkg/", StringComparison.OrdinalIgnoreCase))
                id = Uri.UnescapeDataString(noQuery["/pkg/".Length..]);
            else if (!noQuery.Equals("/pkg", StringComparison.OrdinalIgnoreCase))
            {
                Log("404");
                await WriteRaw(ns, "HTTP/1.1 404 Not Found\r\nContent-Length: 9\r\n" + connOut + "not found", ct);
                return;
            }

            IRangeSource? src = null;
            string? path = null;
            if (!_revoked.ContainsKey(id))
            {
                if (_sources.TryGetValue(id, out var s))
                    src = s;
                else if (_files.TryGetValue(id, out var p) && File.Exists(p))
                    path = p;
            }
            if (src == null && path == null)
            {
                Log("pkg 404");
                await WriteRaw(ns, "HTTP/1.1 404 Not Found\r\nContent-Length: 9\r\n" + connOut + "not found", ct);
                return;
            }
            FileRequested?.Invoke(id);

            long size;
            try
            {
                size = src != null ? src.Length : new FileInfo(path!).Length;
            }
            catch
            {
                return;
            }

            long start = 0, end = size - 1;
            bool partial = false;
            bool unsatisfiable = false;
            foreach (var line in header.Split("\r\n"))
            {
                if (!line.StartsWith("Range:", StringComparison.OrdinalIgnoreCase))
                    continue;
                var spec = line[6..].Trim();
                if (!spec.StartsWith("bytes=", StringComparison.OrdinalIgnoreCase))
                    continue;
                string range = spec[6..].Trim();
                if (range.Contains(',')) // multipart ranges not supported
                    continue;
                var parts = range.Split('-');
                if (parts.Length != 2)
                    continue;
                if (parts[0].Length == 0)
                {
                    // Suffix: last N bytes.
                    if (long.TryParse(parts[1], out var suffix) && suffix > 0)
                    {
                        start = Math.Max(0, size - suffix);
                        end = size - 1;
                        partial = true;
                    }
                }
                else if (long.TryParse(parts[0], out var s))
                {
                    if (s >= size)
                    {
                        unsatisfiable = true;
                        break;
                    }
                    start = s;
                    end = size - 1; // open-ended by default
                    if (parts[1].Length > 0 && long.TryParse(parts[1], out var e))
                        end = Math.Min(e, size - 1);
                    if (end < start)
                    {
                        unsatisfiable = true;
                        break;
                    }
                    partial = true;
                }
            }

            if (unsatisfiable)
            {
                await WriteRaw(ns, $"HTTP/1.1 416 Range Not Satisfiable\r\nContent-Range: bytes */{size}\r\nContent-Length: 0\r\nAccept-Ranges: bytes\r\n" + connOut + "", ct);
                return;
            }

            long length = end - start + 1;
            Log(partial ? $"pkg 206 {start}-{end}/{size}" : $"pkg 200 {size}");
            var h = new StringBuilder();
            h.Append(partial ? "HTTP/1.1 206 Partial Content\r\n" : "HTTP/1.1 200 OK\r\n");
            if (partial)
                h.Append($"Content-Range: bytes {start}-{end}/{size}\r\n");
            h.Append("Content-Type: application/octet-stream\r\n");
            h.Append($"Content-Length: {length}\r\n");
            h.Append("Accept-Ranges: bytes\r\n" + connOut + "");
            await WriteRaw(ns, h.ToString(), ct);

            if (isHead)
                return; // headers only, no body

            try
            {
                using Stream fs = src != null ? src.OpenAt(start) : OpenFileAt(path!, start);
                int bs = Math.Clamp(CopyBufferSize, 64 * 1024, 4 * 1024 * 1024);
                var buf = new byte[bs];
                while (length > 0 && !ct.IsCancellationRequested)
                {
                    int want = (int)Math.Min(buf.Length, length);
                    int got = await fs.ReadAsync(buf.AsMemory(0, want), ct);
                    if (got == 0)
                    {
                        Log($"pkg EOF@{start + (end - start + 1 - length)}");
                        break;
                    }
                    await ns.WriteAsync(buf.AsMemory(0, got), ct);
                    length -= got;
                    Progress?.Invoke(Interlocked.Add(ref _served, got), size);
                    _servedById.AddOrUpdate(id, got, (_, v) => v + got);
                }
                Log($"pkg sent@{start} bytes={end - start + 1 - length}");
                if (length > 0)
                    Log($"pkg short@{start} left={length}");
            }
            catch (Exception ex)
            {
                Log($"pkg ERR@{start} {ex.GetType().Name}: {ex.Message}");
            }
            // Same socket, next request: the console pipelines 16MB
            // chunks over keep-alive connections instead of reconnecting.
            if (wantKeep && handled++ < 200)
                goto ReadNext;
        }
    }

    private static string JsonEscape(string s)
    {
        // Full escaping incl. control chars: titles come from pkg SFO data
        // and must not be able to break the /catalog JSON.
        var sb = new StringBuilder(s.Length + 8);
        foreach (char c in s)
        {
            if (c == '\\') sb.Append("\\\\");
            else if (c == '"') sb.Append("\\\"");
            else if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4"));
            else sb.Append(c);
        }
        return sb.ToString();
    }

    private static async Task WriteRaw(NetworkStream ns, string s, CancellationToken ct)
    {
        try
        {
            var b = Encoding.ASCII.GetBytes(s);
            await ns.WriteAsync(b, ct);
        }
        catch
        {
        }
    }

    private static async Task WriteJson(NetworkStream ns, string json, CancellationToken ct, int code = 200)
    {
        var jb = Encoding.UTF8.GetBytes(json);
        string reason = code == 200 ? "OK" : code == 400 ? "Bad Request" : code == 404 ? "Not Found" : "Error";
        await WriteRaw(ns,
            $"HTTP/1.1 {code} {reason}\r\nContent-Type: application/json; charset=utf-8\r\nAccess-Control-Allow-Origin: *\r\nCache-Control: no-store\r\nContent-Length: {jb.Length}\r\nConnection: close\r\n\r\n", ct);
        try { await ns.WriteAsync(jb, ct); } catch { }
    }

    private static async Task<string> ReadBodyAsync(NetworkStream ns, string already, int contentLength, CancellationToken ct)
    {
        if (contentLength <= 0)
            return already ?? "";
        if (contentLength > 1024 * 1024)
            contentLength = 1024 * 1024;
        var buf = new byte[contentLength];
        int got = 0;
        if (!string.IsNullOrEmpty(already))
        {
            var pre = Encoding.UTF8.GetBytes(already);
            int take = Math.Min(pre.Length, contentLength);
            Buffer.BlockCopy(pre, 0, buf, 0, take);
            got = take;
        }
        while (got < contentLength)
        {
            int n = await ns.ReadAsync(buf.AsMemory(got, contentLength - got), ct);
            if (n <= 0)
                break;
            got += n;
        }
        return Encoding.UTF8.GetString(buf, 0, got);
    }

    private string ResolvePcHost(string hostHdr)
    {
        if (!string.IsNullOrWhiteSpace(PcHost))
            return PcHost.Trim();
        if (!string.IsNullOrWhiteSpace(hostHdr))
        {
            string h = hostHdr;
            int c = h.IndexOf(':');
            if (c > 0)
                h = h[..c];
            if (!string.IsNullOrWhiteSpace(h) && !h.Equals("localhost", StringComparison.OrdinalIgnoreCase))
                return h;
        }
        return "127.0.0.1";
    }

    private string RemoteConfigJson(string hostHdr)
    {
        string pc = ResolvePcHost(hostHdr);
        string ps = ConsoleIp ?? "";
        return "{\"pcIp\":\"" + JsonEscape(pc) +
               "\",\"psIp\":\"" + JsonEscape(ps) +
               "\",\"port\":" + Port +
               ",\"shared\":" + (Shared ? "true" : "false") + "}";
    }

    private async Task<string> RemoteStatusJsonAsync()
    {
        string ps = ConsoleIp ?? "";
        if (string.IsNullOrWhiteSpace(ps))
            return "{\"online\":false,\"busy\":false,\"pull\":false,\"psIp\":\"\"}";
        var (supported, busy) = await ConsoleClient.GetStatusAsync(ps).ConfigureAwait(false);
        bool online = supported || await ConsoleClient.IsOnlineAsync(ps).ConfigureAwait(false);
        var (pull, name, got, want, paused) = await ConsoleClient.GetPullAsync(ps).ConfigureAwait(false);
        return "{\"online\":" + (online ? "true" : "false") +
               ",\"busy\":" + (busy ? "true" : "false") +
               ",\"pull\":" + (pull ? "true" : "false") +
               ",\"pullName\":\"" + JsonEscape(name) + "\"" +
               ",\"pullGot\":" + got +
               ",\"pullWant\":" + want +
               ",\"pullPaused\":" + (paused ? "true" : "false") +
               ",\"psIp\":\"" + JsonEscape(ps) + "\"}";
    }

    private async Task HandleRemotePost(NetworkStream ns, string path, string body, string hostHdr, CancellationToken ct)
    {
        try
        {
            if (!Shared || CatalogProvider == null)
            {
                await WriteJson(ns, "{\"error\":\"Biblioteca no compartida. En el PC pulsa Compartir en consola.\"}", ct, 400);
                return;
            }
            string ps = ConsoleIp ?? "";
            if (string.IsNullOrWhiteSpace(ps) &&
                !path.Equals("/api/remote/pull-pause", StringComparison.OrdinalIgnoreCase) &&
                !path.Equals("/api/remote/pull-cancel", StringComparison.OrdinalIgnoreCase))
            {
                // still need ps for install/copy
            }
            if (string.IsNullOrWhiteSpace(ps))
            {
                await WriteJson(ns, "{\"error\":\"Sin IP de consola en el PC. Ponla arriba y pulsa Probar.\"}", ct, 400);
                return;
            }
            string pc = ResolvePcHost(hostHdr);
            string id = JsonStr(body, "id");
            string familyKey = JsonStr(body, "familyKey");

            if (path.Equals("/api/remote/install", StringComparison.OrdinalIgnoreCase))
            {
                var entry = FindEntry(id);
                if (entry == null || entry.Format != "pkg")
                {
                    await WriteJson(ns, "{\"error\":\"PKG no encontrado en el catálogo.\"}", ct, 404);
                    return;
                }
                var (ok, reply) = await PushEntryAsync(pc, ps, entry).ConfigureAwait(false);
                if (!ok)
                {
                    await WriteJson(ns, "{\"error\":\"" + JsonEscape(ShortReply(reply)) + "\"}", ct, 502);
                    return;
                }
                await WriteJson(ns, "{\"ok\":true,\"message\":\"Instalación encolada: " + JsonEscape(entry.Title) + "\"}", ct);
                return;
            }
            if (path.Equals("/api/remote/install-all", StringComparison.OrdinalIgnoreCase))
            {
                if (string.IsNullOrWhiteSpace(familyKey))
                {
                    await WriteJson(ns, "{\"error\":\"Falta familyKey.\"}", ct, 400);
                    return;
                }
                var rows = CatalogProvider.Invoke()
                    .Where(r => r.Format == "pkg" &&
                                string.Equals(r.FamilyKey, familyKey, StringComparison.OrdinalIgnoreCase))
                    .OrderBy(RoleRank)
                    .ThenBy(r => r.Title, StringComparer.OrdinalIgnoreCase)
                    .ToList();
                if (rows.Count == 0)
                {
                    await WriteJson(ns, "{\"error\":\"Familia vacía o no encontrada.\"}", ct, 404);
                    return;
                }
                int okN = 0;
                string lastErr = "";
                foreach (var e in rows)
                {
                    var (ok, reply) = await PushEntryAsync(pc, ps, e).ConfigureAwait(false);
                    if (ok) okN++;
                    else lastErr = ShortReply(reply);
                    await Task.Delay(350, ct).ConfigureAwait(false);
                }
                if (okN == 0)
                {
                    await WriteJson(ns, "{\"error\":\"" + JsonEscape(lastErr) + "\"}", ct, 502);
                    return;
                }
                await WriteJson(ns,
                    "{\"ok\":true,\"count\":" + okN +
                    ",\"message\":\"Encolados " + okN + "/" + rows.Count + " en la consola\"}", ct);
                return;
            }
            if (path.Equals("/api/remote/copy", StringComparison.OrdinalIgnoreCase))
            {
                var entry = FindEntry(id);
                if (entry == null || entry.Format == "pkg")
                {
                    await WriteJson(ns, "{\"error\":\"Imagen no encontrada en el catálogo.\"}", ct, 404);
                    return;
                }
                string url = $"http://{pc}:{Port}/pkg/{Uri.EscapeDataString(entry.Id)}";
                string remote = "/data/homebrew/" + (string.IsNullOrWhiteSpace(entry.File) ? entry.Id : entry.File);
                var (ok, reply) = await ConsoleClient.PullAsync(ps, url, remote, resume: false).ConfigureAwait(false);
                if (!ok)
                {
                    await WriteJson(ns, "{\"error\":\"" + JsonEscape(ShortReply(reply)) + "\"}", ct, 502);
                    return;
                }
                await WriteJson(ns, "{\"ok\":true,\"message\":\"Copia iniciada: " + JsonEscape(entry.Title) + "\"}", ct);
                return;
            }
            if (path.Equals("/api/remote/pull-pause", StringComparison.OrdinalIgnoreCase))
            {
                bool paused = body.Contains("\"paused\":true", StringComparison.OrdinalIgnoreCase)
                    || body.Contains("\"paused\":1", StringComparison.OrdinalIgnoreCase)
                    || !body.Contains("\"paused\":false", StringComparison.OrdinalIgnoreCase);
                // If client sends paused:false, unpause.
                if (body.Contains("\"paused\":false", StringComparison.OrdinalIgnoreCase) ||
                    body.Contains("\"paused\":0", StringComparison.OrdinalIgnoreCase))
                    paused = false;
                bool ok = await ConsoleClient.PullPauseAsync(ps, paused).ConfigureAwait(false);
                if (!ok)
                {
                    await WriteJson(ns, "{\"error\":\"No se pudo pausar/reanudar la copia.\"}", ct, 502);
                    return;
                }
                await WriteJson(ns, "{\"ok\":true,\"message\":\"" + (paused ? "Copia en pausa." : "Copia reanudada.") + "\"}", ct);
                return;
            }
            if (path.Equals("/api/remote/pull-cancel", StringComparison.OrdinalIgnoreCase))
            {
                bool ok = await ConsoleClient.PullCancelAsync(ps).ConfigureAwait(false);
                if (!ok)
                {
                    await WriteJson(ns, "{\"error\":\"No se pudo cancelar la copia.\"}", ct, 502);
                    return;
                }
                await WriteJson(ns, "{\"ok\":true,\"message\":\"Copia cancelada (el parcial se conserva).\"}", ct);
                return;
            }
            await WriteJson(ns, "{\"error\":\"Ruta remota desconocida.\"}", ct, 404);
        }
        catch (Exception ex)
        {
            await WriteJson(ns, "{\"error\":\"" + JsonEscape(ex.Message) + "\"}", ct, 500);
        }
    }

    private CatalogEntry? FindEntry(string id)
    {
        if (string.IsNullOrWhiteSpace(id) || CatalogProvider == null)
            return null;
        try
        {
            foreach (var r in CatalogProvider.Invoke())
                if (string.Equals(r.Id, id, StringComparison.Ordinal))
                    return r;
        }
        catch { }
        return null;
    }

    private async Task<(bool Ok, string Reply)> PushEntryAsync(string pc, string ps, CatalogEntry entry)
    {
        string url = $"http://{pc}:{Port}/pkg/{Uri.EscapeDataString(entry.Id)}";
        string? icon = entry.HasIcon ? $"http://{pc}:{Port}/icon/{Uri.EscapeDataString(entry.Id)}" : null;
        return await ConsoleClient.PushAsync(ps, url, entry.Title, icon).ConfigureAwait(false);
    }

    private static int RoleRank(CatalogEntry r) => r.Role switch
    {
        "Game" => 0,
        "Patch" => 1,
        "DLC" => 2,
        _ => 3,
    };

    private static string ShortReply(string reply)
    {
        if (string.IsNullOrWhiteSpace(reply))
            return "sin respuesta de la consola";
        reply = reply.Replace("\r", " ").Replace("\n", " ").Trim();
        return reply.Length > 160 ? reply[..160] : reply;
    }

    private static string JsonStr(string body, string key)
    {
        try
        {
            string pat = "\"" + key + "\":\"";
            int i = body.IndexOf(pat, StringComparison.OrdinalIgnoreCase);
            if (i < 0)
                return "";
            i += pat.Length;
            var sb = new StringBuilder();
            for (int j = i; j < body.Length; j++)
            {
                char c = body[j];
                if (c == '\\' && j + 1 < body.Length)
                {
                    sb.Append(body[j + 1]);
                    j++;
                    continue;
                }
                if (c == '"')
                    break;
                sb.Append(c);
            }
            return sb.ToString();
        }
        catch
        {
            return "";
        }
    }

    public void Dispose()
    {
        _cts?.Cancel();
        _listener.Stop();
    }
}
