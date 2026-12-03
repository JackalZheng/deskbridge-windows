using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Diagnostics;
using System.Drawing.Imaging;
using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows.Automation;
using System.Runtime.InteropServices;
using Microsoft.VisualBasic.FileIO;

namespace MuseDesktop;

/// <summary>
/// DeskBridge: a small authenticated HTTP/JSON API served by the app
/// itself, so Muse (over your private Tailscale network) can manage
/// files, run programs and drive Resolve on this PC.
/// See BRIDGE.md for the design. Raw TcpListener instead of HttpListener
/// so no admin URL reservation is needed.
/// </summary>
public sealed class BridgeServer : IDisposable
{
    public const int DefaultPort = 8765;

    /// <summary>
    /// 8765, or DESKBRIDGE_PORT (1024-65535) so a second copy, or a test run,
    /// can run beside an existing instance without touching its port.
    /// </summary>
    public static readonly int Port = ResolvePort();

    private static int ResolvePort() =>
        int.TryParse(Environment.GetEnvironmentVariable("DESKBRIDGE_PORT"), out var p) &&
        p is >= 1024 and <= 65535 ? p : DefaultPort;
    private const long MaxBodyBytes = 64 * 1024 * 1024;
    private const long MaxReadFileBytes = 25 * 1024 * 1024;

    private readonly List<TcpListener> _listeners = new();
    private readonly List<string> _bound = new();
    private readonly object _listenLock = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly string _dataDir;
    private readonly object _logLock = new();

    // Set by MainForm: marshals an action onto the WinForms UI thread
    // (SendKeys needs a thread with a message pump; bridge calls arrive
    // on threadpool threads).
    internal static Action<Action>? UiThreadInvoke;

    public string Token { get; private set; }
    public volatile bool Paused;

    // --- Auth diagnostics (v2.3.1) ---
    // When a call is rejected, the bridge records WHY in one of three
    // categories plus short SHA-256 fingerprints — never the values
    // themselves. This settles whether a rejection is the credential
    // swap not happening (a literal hsurr: surrogate arrives), the
    // header being stripped (no token at all), or a genuinely
    // different token arriving (fingerprint differs from expected).
    public string LastAuthFailureCategory { get; private set; } = "";
    public string LastAuthFailureReceivedFingerprint { get; private set; } = "";
    public string LastAuthFailureAt { get; private set; } = "";
    private int _authFailureCount;
    public int AuthFailureCount => Volatile.Read(ref _authFailureCount);

    public string ExpectedTokenFingerprint => Fingerprint(Token);

    internal static string Fingerprint(string value)
    {
        if (string.IsNullOrEmpty(value)) return "";
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(value));
        return Convert.ToHexString(hash)[..8].ToLowerInvariant();
    }

    /// <summary>
    /// Constant-time check of the Authorization header against the token.
    /// Both sides are hashed first so the comparison always runs over two
    /// 32-byte buffers: a length mismatch neither throws nor short-circuits.
    /// </summary>
    internal bool TokenMatches(string? authHeader)
    {
        var expected = SHA256.HashData(Encoding.UTF8.GetBytes("Bearer " + Token));
        var given = SHA256.HashData(Encoding.UTF8.GetBytes(authHeader ?? ""));
        return CryptographicOperations.FixedTimeEquals(expected, given);
    }

    private void RecordAuthFailure(Request req)
    {
        var auth = req.Auth ?? "";
        string category;
        string received = "";
        if (string.IsNullOrWhiteSpace(auth))
        {
            category = "no_token";
        }
        else if (!auth.StartsWith("Bearer ", StringComparison.Ordinal))
        {
            category = "no_token";
            received = auth;
        }
        else
        {
            received = auth["Bearer ".Length..];
            category = received.StartsWith("hsurr:", StringComparison.Ordinal)
                ? "surrogate_received"
                : "token_mismatch";
        }
        LastAuthFailureCategory = category;
        LastAuthFailureReceivedFingerprint = received.Length > 0 ? Fingerprint(received) : "";
        LastAuthFailureAt = DateTimeOffset.Now.ToString("o");
        Interlocked.Increment(ref _authFailureCount);
        Log(req.Path, $"auth-fail {category} received_fp={LastAuthFailureReceivedFingerprint} " +
                      $"expected_fp={ExpectedTokenFingerprint}", req.RemoteIp);
    }
    public bool Running { get; private set; }
    public string? LastError { get; private set; }

    public BridgeServer(string dataDir)
    {
        _dataDir = dataDir;
        Directory.CreateDirectory(dataDir);
        Token = LoadOrCreateToken();
    }

    /// <summary>The IPv4 addresses the bridge is currently listening on.</summary>
    public string[] BindAddresses
    {
        get { lock (_listenLock) return _bound.ToArray(); }
    }

    // ---------- Who may connect ----------
    // The bridge never binds IPAddress.Any. It listens on loopback plus any
    // local Tailscale address (100.64.0.0/10), and additionally refuses a
    // connection whose peer is outside those two ranges.

    internal static bool IsTailnet(IPAddress ip)
    {
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        if (ip.AddressFamily != AddressFamily.InterNetwork) return false;
        var b = ip.GetAddressBytes();
        return b[0] == 100 && b[1] >= 64 && b[1] <= 127;
    }

    internal static bool IsAllowedPeer(IPAddress? ip) =>
        ip is not null && (IPAddress.IsLoopback(ip) || IsTailnet(ip));

    internal static List<IPAddress> TailnetAddresses()
    {
        var found = new List<IPAddress>();
        try
        {
            foreach (var ni in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
            {
                foreach (var addr in ni.GetIPProperties().UnicastAddresses)
                {
                    if (addr.Address.AddressFamily == AddressFamily.InterNetwork &&
                        IsTailnet(addr.Address))
                    {
                        found.Add(addr.Address);
                    }
                }
            }
        }
        catch { /* report what we have */ }
        return found;
    }

    private string TokenPath => Path.Combine(_dataDir, "bridge-token.txt");
    private string LogPath => Path.Combine(_dataDir, "bridge-log.jsonl");

    private string LoadOrCreateToken()
    {
        try
        {
            if (File.Exists(TokenPath))
            {
                var existing = File.ReadAllText(TokenPath).Trim();
                if (existing.Length >= 24)
                {
                    RestrictToCurrentUser(TokenPath); // tighten a file written by an older build
                    return existing;
                }
            }
        }
        catch { /* regenerate below */ }

        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
        WriteTokenFile(token);
        return token;
    }

    public string RegenerateToken()
    {
        Token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
        WriteTokenFile(Token);
        return Token;
    }

    // Create the file empty, lock its ACL down, and only then put the secret
    // in it, so there is no window where it is readable under a looser ACL.
    private void WriteTokenFile(string token)
    {
        if (!File.Exists(TokenPath)) File.WriteAllText(TokenPath, "");
        RestrictToCurrentUser(TokenPath);
        File.WriteAllText(TokenPath, token);
    }

    // The default %LocalAppData% ACL is already per-user, but a copied,
    // restored or redirected folder can carry a wider one. Make the token
    // file readable by this user and SYSTEM only, with inheritance cut.
    private static void RestrictToCurrentUser(string path)
    {
        try
        {
            if (!OperatingSystem.IsWindows()) return;
            var security = new System.Security.AccessControl.FileSecurity();
            security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
            var me = System.Security.Principal.WindowsIdentity.GetCurrent().User!;
            var system = new System.Security.Principal.SecurityIdentifier(
                System.Security.Principal.WellKnownSidType.LocalSystemSid, null);
            foreach (var sid in new[] { me, system })
            {
                security.AddAccessRule(new System.Security.AccessControl.FileSystemAccessRule(
                    sid, System.Security.AccessControl.FileSystemRights.FullControl,
                    System.Security.AccessControl.AccessControlType.Allow));
            }
            new FileInfo(path).SetAccessControl(security);
        }
        catch { /* best effort: never stop the bridge over an ACL call */ }
    }

    public void Start()
    {
        try
        {
            StartListener(IPAddress.Loopback);
            Running = true;
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            Running = false;
            return;
        }
        RefreshTailnetListeners();
        // Tailscale may connect after the app started; pick up new addresses.
        _ = Task.Run(async () =>
        {
            try
            {
                while (!_stop.IsCancellationRequested)
                {
                    await Task.Delay(30000, _stop.Token);
                    RefreshTailnetListeners();
                }
            }
            catch { /* stopping */ }
        });
    }

    private void StartListener(IPAddress address)
    {
        var text = address.ToString();
        lock (_listenLock)
        {
            if (_bound.Contains(text)) return;
        }
        var listener = new TcpListener(address, Port);
        listener.Start();
        lock (_listenLock)
        {
            _listeners.Add(listener);
            _bound.Add(text);
        }
        _ = Task.Run(() => AcceptLoop(listener));
    }

    /// <summary>Listen on a Tailscale address that appeared after start-up (the Setup window calls this).</summary>
    public void RefreshAddresses() => RefreshTailnetListeners();

    private void RefreshTailnetListeners()
    {
        foreach (var ip in TailnetAddresses())
        {
            try { StartListener(ip); }
            catch (Exception ex) { Log("-", "tailnet bind failed " + ip + ": " + ex.Message); }
        }
    }

    private async Task AcceptLoop(TcpListener listener)
    {
        while (!_stop.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await listener.AcceptTcpClientAsync(_stop.Token);
            }
            catch (OperationCanceledException) { break; }
            catch (ObjectDisposedException) { break; }
            catch
            {
                try { await Task.Delay(100, _stop.Token); } catch { break; }
                continue;
            }
            _ = Task.Run(() => HandleClient(client));
        }
    }

    // ---------- HTTP plumbing ----------

    internal sealed class Request
    {
        public string Method = "";
        public string Path = "";
        public string? Body;
        public string? Auth;
        public IPAddress? RemoteIp;
        public long ContentLength;
        public string? Host;
        public bool HasOrigin;
        public bool HasSecFetch;
        public JsonDocument? Json;
        public JsonElement Root => Json!.RootElement;
    }

    // Limits. Everything below is checked before a body is allocated, and
    // before authentication succeeds only headers are ever read.
    private const int MaxHeaderBytes = 32 * 1024;
    private const int MaxHeaderLines = 100;
    private const int HeaderDeadlineMs = 15_000;   // whole header block (slowloris)
    private const int BodyDeadlineMs = 120_000;    // whole body, authenticated callers only
    private const int MaxConcurrentConnections = 32;
    private int _activeConnections;

    private void HandleClient(TcpClient client)
    {
        using (client)
        {
            if (Interlocked.Increment(ref _activeConnections) > MaxConcurrentConnections)
            {
                Interlocked.Decrement(ref _activeConnections);
                return; // over the cap: drop silently, cheapest possible response
            }
            System.Threading.Timer? deadline = null;
            try
            {
                var remoteIp = (client.Client.RemoteEndPoint as IPEndPoint)?.Address;
                if (!IsAllowedPeer(remoteIp))
                {
                    return; // defense in depth: only loopback and Tailscale peers
                }
                client.ReceiveTimeout = 30000;
                client.SendTimeout = 30000;
                var stream = client.GetStream();
                // Overall deadlines: a per-read timeout alone lets a client hold
                // a slot by trickling one byte every few seconds.
                deadline = new System.Threading.Timer(_ =>
                {
                    try { client.Close(); } catch { }
                }, null, HeaderDeadlineMs, Timeout.Infinite);

                var input = new BufferedStream(stream, 8192);
                var req = ReadHeaders(input, out var headerStatus, out var headerError);
                if (req is null)
                {
                    if (headerStatus != 0)
                    {
                        WriteResponse(stream, headerStatus, Err(headerError));
                    }
                    return;
                }
                req.RemoteIp = remoteIp;
                var path = NormalizePath(req.Path);

                // Reject before reading any body: an unauthenticated caller can
                // make the server buffer nothing.
                var early = Preflight(req, path);
                if (early is { } rejected)
                {
                    DrainSmallBody(input, req);
                    WriteResponse(stream, rejected.Item1, rejected.Item2);
                    return;
                }

                deadline.Change(BodyDeadlineMs, Timeout.Infinite);
                var bodyStatus = ReadBody(input, req);
                if (bodyStatus != 0)
                {
                    WriteResponse(stream, bodyStatus, Err(bodyStatus == 413
                        ? "request body too large (64 MB cap)"
                        : "request body incomplete"));
                    return;
                }
                deadline.Change(Timeout.Infinite, Timeout.Infinite);

                var (status, payload) = Execute(req, path);
                WriteResponse(stream, status, payload);
            }
            catch
            {
                // Client went away mid-request or hit a deadline; nothing useful to do.
            }
            finally
            {
                deadline?.Dispose();
                Interlocked.Decrement(ref _activeConnections);
            }
        }
    }

    private static string NormalizePath(string rawPath)
    {
        var path = rawPath.TrimEnd('/');
        return path.Length == 0 ? "/health" : path;
    }

    /// <summary>Reads and validates the request line and headers only.</summary>
    private static Request? ReadHeaders(Stream input, out int errorStatus, out string error)
    {
        errorStatus = 0;
        error = "";
        var headerBytes = new List<byte>();
        var window = new byte[4];
        int b;
        var complete = false;
        while ((b = input.ReadByte()) != -1)
        {
            headerBytes.Add((byte)b);
            window[0] = window[1]; window[1] = window[2]; window[2] = window[3]; window[3] = (byte)b;
            if (window[0] == '\r' && window[1] == '\n' && window[2] == '\r' && window[3] == '\n')
            {
                complete = true;
                break;
            }
            if (headerBytes.Count > MaxHeaderBytes)
            {
                errorStatus = 431;
                error = "request headers too large";
                return null;
            }
        }
        if (!complete)
        {
            return null; // empty or truncated: nothing to answer
        }

        var headerText = Encoding.ASCII.GetString(headerBytes.ToArray());
        var lines = headerText.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length == 0 || lines.Length > MaxHeaderLines)
        {
            errorStatus = lines.Length == 0 ? 400 : 431;
            error = lines.Length == 0 ? "malformed request" : "too many request headers";
            return null;
        }
        var first = lines[0].Split(' ');
        if (first.Length != 3 || !first[2].StartsWith("HTTP/1.", StringComparison.Ordinal))
        {
            errorStatus = 400;
            error = "malformed request line";
            return null;
        }
        var rawPath = first[1].Split('?')[0];
        // Proxies may send the absolute-URI form (GET http://host:port/health);
        // normalize it to just the path or routing/auth checks miss.
        if (rawPath.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            rawPath.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            if (Uri.TryCreate(rawPath, UriKind.Absolute, out var abs))
            {
                rawPath = abs.AbsolutePath;
            }
        }
        var req = new Request { Method = first[0], Path = rawPath };
        var sawContentLength = false;
        foreach (var line in lines.Skip(1))
        {
            var idx = line.IndexOf(':');
            if (idx < 0) continue;
            var name = line[..idx].Trim();
            var value = line[(idx + 1)..].Trim();
            if (name.Equals("Content-Length", StringComparison.OrdinalIgnoreCase))
            {
                if (sawContentLength || !long.TryParse(value, out var cl) || cl < 0)
                {
                    errorStatus = 400;
                    error = "invalid Content-Length";
                    return null;
                }
                sawContentLength = true;
                req.ContentLength = cl;
            }
            else if (name.Equals("Transfer-Encoding", StringComparison.OrdinalIgnoreCase))
            {
                errorStatus = 400;
                error = "Transfer-Encoding is not supported; send Content-Length";
                return null;
            }
            else if (name.Equals("Authorization", StringComparison.OrdinalIgnoreCase))
            {
                req.Auth = value;
            }
            else if (name.Equals("Host", StringComparison.OrdinalIgnoreCase))
            {
                if (req.Host is not null)
                {
                    errorStatus = 400;
                    error = "duplicate Host header";
                    return null;
                }
                req.Host = value;
            }
            else if (name.Equals("Origin", StringComparison.OrdinalIgnoreCase))
            {
                req.HasOrigin = true;
            }
            else if (name.StartsWith("Sec-Fetch-", StringComparison.OrdinalIgnoreCase))
            {
                // Only browsers send these, and page script cannot forge or remove them.
                req.HasSecFetch = true;
            }
        }
        return req;
    }

    // Reads the (already declared) body. Returns 0 on success, else an HTTP status.
    private static int ReadBody(Stream input, Request req)
    {
        var length = req.ContentLength;
        if (length <= 0) return 0;
        if (length > MaxBodyBytes) return 413;
        var buf = new byte[length];
        var read = 0;
        while (read < buf.Length)
        {
            var n = input.Read(buf, read, buf.Length - read);
            if (n <= 0) break;
            read += n;
        }
        if (read < buf.Length) return 400;
        req.Body = Encoding.UTF8.GetString(buf, 0, read);
        if (!string.IsNullOrWhiteSpace(req.Body))
        {
            try { req.Json = JsonDocument.Parse(req.Body); } catch { /* leave null */ }
        }
        return 0;
    }

    // Consumes a small unread body so the client reliably sees our error
    // response instead of a connection reset. Large bodies are not read.
    private static void DrainSmallBody(Stream input, Request req)
    {
        try
        {
            var left = req.ContentLength;
            if (left <= 0 || left > 64 * 1024) return;
            var scratch = new byte[4096];
            while (left > 0)
            {
                var n = input.Read(scratch, 0, (int)Math.Min(scratch.Length, left));
                if (n <= 0) break;
                left -= n;
            }
        }
        catch { /* best effort */ }
    }

    private static void WriteResponse(NetworkStream stream, int status, string payload)
    {
        var body = Encoding.UTF8.GetBytes(payload);
        var reason = status switch
        {
            200 => "OK", 400 => "Bad Request", 401 => "Unauthorized",
            403 => "Forbidden", 404 => "Not Found", 405 => "Method Not Allowed",
            413 => "Payload Too Large", 423 => "Locked", 429 => "Too Many Requests",
            431 => "Request Header Fields Too Large",
            _ => "Error",
        };
        // No Access-Control-* headers, ever: browsers must not be able to
        // read bridge responses cross-origin.
        var head = Encoding.ASCII.GetBytes(
            $"HTTP/1.1 {status} {reason}\r\nContent-Type: application/json; charset=utf-8\r\n" +
            "Cache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\n" +
            $"Content-Length: {body.Length}\r\nConnection: close\r\n\r\n");
        stream.Write(head, 0, head.Length);
        stream.Write(body, 0, body.Length);
        stream.Flush();
    }

    private static string Ok(object data) =>
        JsonSerializer.Serialize(new { ok = true, data });

    private static string Err(string message) =>
        JsonSerializer.Serialize(new { ok = false, error = message });

    private const long MaxLogBytes = 10L * 1024 * 1024;
    private const int LogArchives = 5;

    private static string Clip(string value, int max) =>
        value.Length <= max ? value : value[..max] + "…";

    private void Log(string path, string summary, IPAddress? ip = null)
    {
        try
        {
            lock (_logLock)
            {
                RotateLogIfNeeded();
                var line = JsonSerializer.Serialize(new
                {
                    t = DateTimeOffset.Now.ToString("o"),
                    ip = ip?.ToString(),
                    path = Clip(path, 200),
                    summary = Clip(summary, 600),
                });
                File.AppendAllText(LogPath, line + "\n");
            }
        }
        catch { /* logging must never break the bridge */ }
    }

    // Caller holds _logLock. bridge-log.jsonl -> .1 -> ... -> .5 (oldest dropped),
    // so the log never grows beyond about 60 MB in total.
    private void RotateLogIfNeeded()
    {
        var current = new FileInfo(LogPath);
        if (!current.Exists || current.Length < MaxLogBytes) return;
        var oldest = LogPath + "." + LogArchives;
        if (File.Exists(oldest)) File.Delete(oldest);
        for (var i = LogArchives - 1; i >= 1; i--)
        {
            var from = LogPath + "." + i;
            if (File.Exists(from)) File.Move(from, LogPath + "." + (i + 1));
        }
        File.Move(LogPath, LogPath + ".1");
    }

    // What an audit line records about a call: short, non-secret fields
    // (paths, program, window title) verbatim and clipped; free-form payloads
    // (script, code, text, args, base64, ...) as a length only, so a secret
    // inside a script or file body never lands in the log.
    private static readonly HashSet<string> LoggedFields = new(StringComparer.Ordinal)
    {
        "path", "from", "to", "root", "program", "target", "title", "name",
        "mode", "kind", "action", "pattern", "cwd",
    };

    private static string AuditDetail(Request req)
    {
        try
        {
            if (req.Json is null || req.Root.ValueKind != JsonValueKind.Object) return "";
            var sb = new StringBuilder();
            foreach (var prop in req.Root.EnumerateObject())
            {
                if (prop.Value.ValueKind != JsonValueKind.String) continue;
                var text = prop.Value.GetString() ?? "";
                sb.Append(' ').Append(prop.Name);
                if (LoggedFields.Contains(prop.Name)) sb.Append('=').Append(Clip(text, 150));
                else sb.Append(".len=").Append(text.Length);
            }
            return sb.ToString();
        }
        catch { return ""; }
    }

    public string[] RecentLog(int count = 50)
    {
        try
        {
            count = Math.Clamp(count, 1, 1000);
            lock (_logLock)
            {
                if (!File.Exists(LogPath)) return Array.Empty<string>();
                var lines = File.ReadAllLines(LogPath);
                return lines.Skip(Math.Max(0, lines.Length - count)).ToArray();
            }
        }
        catch { return Array.Empty<string>(); }
    }

    // ---------- Routing ----------

    /// <summary>
    /// DNS-rebinding defence: the Host must be a loopback or Tailscale IP
    /// literal, "localhost", or this machine's own single-label name. A name
    /// an attacker controls (evil.example) can resolve to 127.0.0.1 but still
    /// arrives with its own name in Host, so it is refused.
    /// </summary>
    internal static bool IsAllowedHost(string? hostHeader)
    {
        if (string.IsNullOrWhiteSpace(hostHeader)) return false;
        var h = hostHeader.Trim();
        string name;
        if (h.StartsWith('['))
        {
            var end = h.IndexOf(']');
            if (end < 0) return false;
            name = h[1..end];
        }
        else
        {
            var colon = h.LastIndexOf(':');
            name = colon >= 0 ? h[..colon] : h;
        }
        if (name.Equals("localhost", StringComparison.OrdinalIgnoreCase)) return true;
        if (name.Equals(Environment.MachineName, StringComparison.OrdinalIgnoreCase)) return true;
        return IPAddress.TryParse(name, out var ip) && (IPAddress.IsLoopback(ip) || IsTailnet(ip));
    }

    // Rejections from a browser are worth a log line, but a hostile page can
    // fire them in a loop, so each reason is logged at most once per 10 s.
    private readonly Dictionary<string, long> _lastRejectLog = new();

    private void LogRejected(Request req, string reason)
    {
        var now = Environment.TickCount64;
        lock (_lastRejectLog)
        {
            if (_lastRejectLog.TryGetValue(reason, out var last) && now - last < 10_000) return;
            _lastRejectLog[reason] = now;
        }
        Log(req.Path, "rejected " + reason, req.RemoteIp);
    }

    // ---------- Brute-force throttle ----------
    // 10 failed attempts from one peer within 60 s lock that peer out for 60 s.
    // The token is 256 bits so guessing is infeasible regardless; this mainly
    // stops a noisy client from flooding the audit log and burning CPU.
    private const int MaxAuthFailures = 10;
    private const long FailureWindowMs = 60_000;
    private const long LockoutMs = 60_000;

    private sealed class FailureState
    {
        public int Count;
        public long WindowStart;
        public long LockedUntil;
    }

    private readonly Dictionary<string, FailureState> _failures = new();

    private static string PeerKey(Request req) => req.RemoteIp?.ToString() ?? "?";

    private int LockoutSecondsLeft(Request req)
    {
        var now = Environment.TickCount64;
        lock (_failures)
        {
            if (_failures.TryGetValue(PeerKey(req), out var st) && st.LockedUntil > now)
            {
                return (int)Math.Ceiling((st.LockedUntil - now) / 1000.0);
            }
        }
        return 0;
    }

    private void NoteAuthFailure(Request req)
    {
        var now = Environment.TickCount64;
        var lockedNow = false;
        lock (_failures)
        {
            var key = PeerKey(req);
            if (!_failures.TryGetValue(key, out var st))
            {
                st = new FailureState { WindowStart = now };
                _failures[key] = st;
            }
            if (now - st.WindowStart > FailureWindowMs)
            {
                st.WindowStart = now;
                st.Count = 0;
            }
            st.Count++;
            if (st.Count >= MaxAuthFailures)
            {
                st.LockedUntil = now + LockoutMs;
                st.Count = 0;
                lockedNow = true;
            }
        }
        if (lockedNow)
        {
            Log(req.Path, $"auth-lockout {MaxAuthFailures} failures; peer locked for {LockoutMs / 1000}s", req.RemoteIp);
        }
    }

    private void ClearAuthFailures(Request req)
    {
        lock (_failures) _failures.Remove(PeerKey(req));
    }

    // Everything that can reject a request before its body is read.
    private (int, string)? Preflight(Request req, string path)
    {
        // Browser protections come first and apply to every route, /health
        // included. The bridge is an API for non-browser clients; a page in
        // the user's own browser (CSRF) or a rebound DNS name must never reach it.
        if (req.Method != "GET" && req.Method != "POST")
        {
            // Also answers CORS preflight (OPTIONS) with no Access-Control headers.
            return (405, Err("only GET and POST are supported"));
        }
        if (req.HasOrigin || req.HasSecFetch)
        {
            LogRejected(req, "browser-origin");
            return (403, Err("browser-originated requests are not allowed"));
        }
        if (!IsAllowedHost(req.Host))
        {
            LogRejected(req, "host-not-allowed");
            return (403, Err("Host header not allowed; use 127.0.0.1, localhost or a Tailscale address"));
        }

        if (path == "/health")
        {
            return null;
        }
        var retryAfter = LockoutSecondsLeft(req);
        if (retryAfter > 0)
        {
            // Locked out: do not even compare, so guessing gains nothing by
            // eventually hitting the right value while locked.
            return (429, Err($"too many failed authentication attempts; retry in {retryAfter}s"));
        }
        if (!TokenMatches(req.Auth))
        {
            RecordAuthFailure(req);
            NoteAuthFailure(req);
            return (401, Err("missing or wrong bridge token"));
        }
        ClearAuthFailures(req);
        if (Paused)
        {
            return (423, Err("bridge is paused on the laptop — resume it from the DeskBridge tray icon"));
        }
        return null;
    }

    private (int, string) Execute(Request req, string path)
    {
        if (path == "/health")
        {
            var ver = typeof(BridgeServer).Assembly.GetName().Version;
            var version = ver is null ? "unknown" : $"{ver.Major}.{ver.Minor}.{ver.Build}";
            return (200, Ok(new { bridge = "deskbridge", version, running = Running, paused = Paused }));
        }

        try
        {
            var result = Route(req, path);
            Log(path, "ok" + AuditDetail(req), req.RemoteIp);
            return (200, Ok(result));
        }
        catch (BridgeException ex)
        {
            Log(path, "error: " + ex.Message + AuditDetail(req), req.RemoteIp);
            return (ex.Status, Err(ex.Message));
        }
        catch (Exception ex)
        {
            Log(path, "error: " + ex.Message + AuditDetail(req), req.RemoteIp);
            return (400, Err(ex.Message));
        }
    }

    private sealed class BridgeException : Exception
    {
        public int Status { get; }
        public BridgeException(string message, int status = 400) : base(message) { Status = status; }
    }

    private object Route(Request req, string path)
    {
        return path switch
        {
            "/info" => Info(),
            "/log" => RecentLog(GetInt(req, "count", 50)),
            // files
            "/files/list" => FilesList(req),
            "/files/stat" => FilesStat(req),
            "/files/search" => FilesSearch(req),
            "/files/read-text" => FilesReadText(req),
            "/files/read-base64" => FilesReadBase64(req),
            "/files/write-text" => FilesWrite(req, binary: false),
            "/files/write-base64" => FilesWrite(req, binary: true),
            "/files/mkdir" => FilesMkdir(req),
            "/files/copy" => FilesCopyMove(req, move: false),
            "/files/move" => FilesCopyMove(req, move: true),
            "/files/trash" => FilesTrash(req),
            "/files/delete" => FilesDelete(req),
            "/files/zip" => FilesZip(req),
            "/files/unzip" => FilesUnzip(req),
            "/files/hash" => FilesHash(req),
            "/files/open" => FilesOpen(req),
            "/files/reveal" => FilesReveal(req),
            // exec + apps
            "/exec/run" => ExecRun(req),
            "/exec/powershell" => ExecPowerShell(req),
            "/apps/list" => AppsList(),
            "/apps/launch" => AppsLaunch(req),
            "/apps/focus" => AppsFocus(req),
            "/apps/close" => AppsClose(req),
            "/apps/kill" => AppsKill(req),
            "/screen/screenshot" => ScreenShot(),
            // ui automation
            "/ui/windows" => UiWindows(),
            "/ui/tree" => UiTree(req),
            "/ui/click" => UiClick(req),
            "/ui/set-text" => UiSetText(req),
            "/ui/type" => UiType(req),
            "/ui/key" => UiKey(req),
            // resolve (other file)
            _ => BridgeApps.Route(this, req, path)
                ?? throw new BridgeException("unknown endpoint: " + path, 404),
        };
    }

    // ---------- JSON helpers (shared with BridgeApps) ----------

    internal static string GetString(Request req, string name, bool required = true)
    {
        if (req.Json is not null && req.Root.ValueKind == JsonValueKind.Object &&
            req.Root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String)
        {
            return v.GetString()!;
        }
        if (required) throw new BridgeException("missing string field: " + name);
        return "";
    }

    internal static string GetStringOpt(Request req, string name, string fallback = "")
    {
        if (req.Json is not null && req.Root.ValueKind == JsonValueKind.Object &&
            req.Root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String)
        {
            return v.GetString() ?? fallback;
        }
        return fallback;
    }

    internal static int GetInt(Request req, string name, int fallback)
    {
        if (req.Json is not null && req.Root.ValueKind == JsonValueKind.Object &&
            req.Root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number &&
            v.TryGetInt32(out var n))
        {
            return n;
        }
        return fallback;
    }

    internal static bool GetBool(Request req, string name, bool fallback = false)
    {
        if (req.Json is not null && req.Root.ValueKind == JsonValueKind.Object &&
            req.Root.TryGetProperty(name, out var v) &&
            (v.ValueKind == JsonValueKind.True || v.ValueKind == JsonValueKind.False))
        {
            return v.GetBoolean();
        }
        return fallback;
    }

    internal static string[] GetStringArray(Request req, string name)
    {
        var list = new List<string>();
        if (req.Json is not null && req.Root.ValueKind == JsonValueKind.Object &&
            req.Root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in v.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String) list.Add(item.GetString()!);
            }
        }
        return list.ToArray();
    }

    internal static string RequirePath(Request req, string name = "path") => GetString(req, name);

    internal static void RequireConfirm(Request req, string what)
    {
        if (!GetBool(req, "confirm"))
        {
            throw new BridgeException(what + " requires \"confirm\": true in the request");
        }
    }

    // ---------- Info ----------

    private object Info()
    {
        var drives = DriveInfo.GetDrives()
            .Where(d => d.IsReady)
            .Select(d => new
            {
                name = d.Name,
                label = d.VolumeLabel,
                totalGB = Math.Round(d.TotalSize / 1073741824.0, 1),
                freeGB = Math.Round(d.AvailableFreeSpace / 1073741824.0, 1),
            }).ToArray();

        var tailnet = TailnetAddresses().Select(a => a.ToString()).ToList();

        return new
        {
            computer = Environment.MachineName,
            user = Environment.UserName,
            os = Environment.OSVersion.VersionString,
            arch = RuntimeInformation.OSArchitecture.ToString(),
            dotnet = Environment.Version.ToString(),
            port = Port,
            tailnetAddresses = tailnet,
            bridgeAddresses = tailnet.Select(ip => $"http://{ip}:{Port}").ToArray(),
            listeningOn = BindAddresses,
            home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            desktop = Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
            documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            downloads = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"),
            drives,
            resolve = BridgeApps.ResolveDetect(),
        };
    }

    // ---------- Files ----------

    private static object FileEntry(string fullPath)
    {
        var fi = new FileInfo(fullPath);
        var isDir = Directory.Exists(fullPath);
        return new
        {
            name = Path.GetFileName(fullPath),
            path = fullPath,
            dir = isDir,
            size = isDir ? (long?)null : fi.Length,
            modified = (isDir ? Directory.GetLastWriteTime(fullPath) : fi.LastWriteTime).ToString("o"),
        };
    }

    private object FilesList(Request req)
    {
        var dir = RequirePath(req);
        if (!Directory.Exists(dir)) throw new BridgeException("folder not found: " + dir);
        var entries = Directory.EnumerateFileSystemEntries(dir)
            .OrderByDescending(Directory.Exists).ThenBy(p => p, StringComparer.OrdinalIgnoreCase)
            .Take(2000).Select(FileEntry).ToArray();
        return new { path = dir, count = entries.Length, entries };
    }

    private object FilesStat(Request req)
    {
        var path = RequirePath(req);
        if (!File.Exists(path) && !Directory.Exists(path))
        {
            throw new BridgeException("not found: " + path);
        }
        return FileEntry(path);
    }

    private object FilesSearch(Request req)
    {
        var root = RequirePath(req, "root");
        var pattern = GetStringOpt(req, "pattern", "*");
        var max = GetInt(req, "max", 200);
        if (!Directory.Exists(root)) throw new BridgeException("folder not found: " + root);
        var results = new List<object>();
        var pending = new Stack<string>();
        pending.Push(root);
        while (pending.Count > 0 && results.Count < max)
        {
            var dir = pending.Pop();
            try
            {
                foreach (var entry in Directory.EnumerateFileSystemEntries(dir, pattern))
                {
                    results.Add(FileEntry(entry));
                    if (results.Count >= max) break;
                }
                foreach (var sub in Directory.EnumerateDirectories(dir))
                {
                    pending.Push(sub);
                }
            }
            catch { /* skip unreadable folders */ }
        }
        return new { root, pattern, count = results.Count, results };
    }

    private object FilesReadText(Request req)
    {
        var path = RequirePath(req);
        var fi = new FileInfo(path);
        if (!fi.Exists) throw new BridgeException("file not found: " + path);
        if (fi.Length > MaxReadFileBytes) throw new BridgeException("file too large to read (25 MB cap): " + fi.Length + " bytes");
        return new { path, size = fi.Length, text = File.ReadAllText(path) };
    }

    private object FilesReadBase64(Request req)
    {
        var path = RequirePath(req);
        var fi = new FileInfo(path);
        if (!fi.Exists) throw new BridgeException("file not found: " + path);
        if (fi.Length > MaxReadFileBytes) throw new BridgeException("file too large to read (25 MB cap): " + fi.Length + " bytes");
        return new { path, size = fi.Length, base64 = Convert.ToBase64String(File.ReadAllBytes(path)) };
    }

    private object FilesWrite(Request req, bool binary)
    {
        var path = RequirePath(req);
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        if (binary)
        {
            var bytes = Convert.FromBase64String(GetString(req, "base64"));
            File.WriteAllBytes(path, bytes);
            return new { path, size = bytes.Length };
        }
        var text = GetString(req, "text");
        File.WriteAllText(path, text);
        return new { path, size = new FileInfo(path).Length };
    }

    private object FilesMkdir(Request req)
    {
        var path = RequirePath(req);
        Directory.CreateDirectory(path);
        return new { path };
    }

    private object FilesCopyMove(Request req, bool move)
    {
        var from = RequirePath(req, "from");
        var to = RequirePath(req, "to");
        var overwrite = GetBool(req, "overwrite");
        var destDir = Path.GetDirectoryName(to);
        if (!string.IsNullOrEmpty(destDir)) Directory.CreateDirectory(destDir);
        if (Directory.Exists(from))
        {
            if (move)
            {
                Directory.Move(from, to);
            }
            else
            {
                CopyDirectory(from, to, overwrite);
            }
        }
        else if (File.Exists(from))
        {
            if (move) File.Move(from, to, overwrite);
            else File.Copy(from, to, overwrite);
        }
        else
        {
            throw new BridgeException("not found: " + from);
        }
        return new { from, to };
    }

    private static void CopyDirectory(string from, string to, bool overwrite)
    {
        Directory.CreateDirectory(to);
        foreach (var file in Directory.EnumerateFiles(from))
        {
            File.Copy(file, Path.Combine(to, Path.GetFileName(file)), overwrite);
        }
        foreach (var sub in Directory.EnumerateDirectories(from))
        {
            CopyDirectory(sub, Path.Combine(to, Path.GetFileName(sub)), overwrite);
        }
    }

    private object FilesTrash(Request req)
    {
        var path = RequirePath(req);
        if (Directory.Exists(path))
        {
            FileSystem.DeleteDirectory(path, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
        }
        else if (File.Exists(path))
        {
            FileSystem.DeleteFile(path, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
        }
        else
        {
            throw new BridgeException("not found: " + path);
        }
        return new { path, recycled = true };
    }

    private object FilesDelete(Request req)
    {
        RequireConfirm(req, "permanent delete");
        var path = RequirePath(req);
        if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
        else if (File.Exists(path)) File.Delete(path);
        else throw new BridgeException("not found: " + path);
        return new { path, deleted = true };
    }

    private object FilesZip(Request req)
    {
        var from = RequirePath(req, "from");
        var to = RequirePath(req, "to");
        if (File.Exists(to) && !GetBool(req, "overwrite")) throw new BridgeException("zip already exists: " + to);
        if (File.Exists(to)) File.Delete(to);
        if (Directory.Exists(from)) ZipFile.CreateFromDirectory(from, to, CompressionLevel.Fastest, includeBaseDirectory: true);
        else if (File.Exists(from))
        {
            using var archive = ZipFile.Open(to, ZipArchiveMode.Create);
            archive.CreateEntryFromFile(from, Path.GetFileName(from), CompressionLevel.Fastest);
        }
        else throw new BridgeException("not found: " + from);
        return new { from, to, size = new FileInfo(to).Length };
    }

    private object FilesUnzip(Request req)
    {
        var from = RequirePath(req, "from");
        var to = RequirePath(req, "to");
        if (!File.Exists(from)) throw new BridgeException("not found: " + from);
        Directory.CreateDirectory(to);

        using var archive = ZipFile.OpenRead(from);
        ValidateZipEntries(archive, to);
        archive.ExtractToDirectory(to, overwriteFiles: GetBool(req, "overwrite"));
        return new { from, to };
    }

    private const int MaxUnzipEntries = 100_000;
    private const long MaxUnzipBytes = 10L * 1024 * 1024 * 1024;

    // Zip slip: an entry named ..\..\Startup\x.exe, an absolute path or an
    // NTFS stream (a:b) must not be written outside the target folder. The
    // framework refuses most of these too; this check is explicit so it does
    // not depend on that, and it also bounds entry count and expanded size.
    internal static void ValidateZipEntries(ZipArchive archive, string target)
    {
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(target));
        var rootPrefix = root + Path.DirectorySeparatorChar;
        long total = 0;
        var count = 0;
        foreach (var entry in archive.Entries)
        {
            if (++count > MaxUnzipEntries)
            {
                throw new BridgeException("zip has too many entries (limit " + MaxUnzipEntries + ")");
            }
            total += entry.Length;
            if (total > MaxUnzipBytes)
            {
                throw new BridgeException("zip expands beyond the 10 GB limit");
            }
            var name = entry.FullName;
            var segments = name.Split('/', '\\');
            if (name.Length == 0 || name.Contains(':') || name[0] == '/' || name[0] == '\\' ||
                segments.Any(seg => seg == ".."))
            {
                throw new BridgeException("unsafe zip entry refused: " + Clip(name, 120));
            }
            var dest = Path.GetFullPath(Path.Combine(root, name));
            if (!dest.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(dest, root, StringComparison.OrdinalIgnoreCase))
            {
                throw new BridgeException("unsafe zip entry refused: " + Clip(name, 120));
            }
        }
    }

    private object FilesHash(Request req)
    {
        var path = RequirePath(req);
        using var stream = File.OpenRead(path);
        var hash = SHA256.HashData(stream);
        return new { path, sha256 = Convert.ToHexString(hash).ToLowerInvariant(), size = new FileInfo(path).Length };
    }

    private object FilesOpen(Request req)
    {
        var path = RequirePath(req);
        Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        return new { path, opened = true };
    }

    private object FilesReveal(Request req)
    {
        var path = RequirePath(req);
        // The path is embedded in a quoted explorer.exe argument; a quote in
        // it would end the quoting and add arguments of the caller's choosing.
        if (path.Contains('"')) throw new BridgeException("path may not contain a double quote");
        Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + path + "\"") { UseShellExecute = true });
        return new { path, revealed = true };
    }

    // ---------- Exec & apps ----------

    internal static object RunProcess(string fileName, string arguments, string? cwd,
        int timeoutMs, string? stdinText = null)
    {
        var psi = new ProcessStartInfo
        {
            FileName = fileName,
            Arguments = arguments,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = stdinText is not null,
            CreateNoWindow = true,
        };
        if (!string.IsNullOrEmpty(cwd)) psi.WorkingDirectory = cwd;
        using var proc = new Process { StartInfo = psi };
        proc.Start();
        if (stdinText is not null)
        {
            proc.StandardInput.Write(stdinText);
            proc.StandardInput.Close();
        }
        var stdoutTask = proc.StandardOutput.ReadToEndAsync();
        var stderrTask = proc.StandardError.ReadToEndAsync();
        if (!proc.WaitForExit(Math.Clamp(timeoutMs, 1000, 600000)))
        {
            try { proc.Kill(entireProcessTree: true); } catch { }
            return new
            {
                exitCode = (int?)null,
                timedOut = true,
                stdout = Truncate(stdoutTask.Result),
                stderr = Truncate(stderrTask.Result),
            };
        }
        return new
        {
            exitCode = (int?)proc.ExitCode,
            timedOut = false,
            stdout = Truncate(stdoutTask.Result),
            stderr = Truncate(stderrTask.Result),
        };
    }

    private static string Truncate(string s) =>
        s.Length <= 200000 ? s : s[..200000] + "\n…[truncated]";

    private object ExecRun(Request req)
    {
        var program = GetString(req, "program");
        var args = GetStringOpt(req, "args", "");
        var cwd = GetStringOpt(req, "cwd", "");
        var timeout = GetInt(req, "timeoutMs", 60000);
        return RunProcess(program, args, string.IsNullOrEmpty(cwd) ? null : cwd, timeout);
    }

    private object ExecPowerShell(Request req)
    {
        var script = GetString(req, "script");
        var timeout = GetInt(req, "timeoutMs", 120000);
        // Pass the script on stdin to avoid quoting/escaping traps.
        return RunProcess("powershell.exe",
            "-NoProfile -NonInteractive -ExecutionPolicy Bypass -Command -",
            null, timeout, stdinText: script);
    }

    private static IEnumerable<Process> WindowProcesses()
    {
        foreach (var p in Process.GetProcesses())
        {
            bool hasWindow = false;
            try { hasWindow = p.MainWindowHandle != IntPtr.Zero; } catch { }
            if (hasWindow) yield return p;
            else p.Dispose();
        }
    }

    private object AppsList()
    {
        var list = new List<object>();
        foreach (var p in WindowProcesses())
        {
            using (p)
            {
                list.Add(new
                {
                    pid = SafeGet(() => p.Id),
                    name = SafeGet(() => p.ProcessName),
                    title = SafeGet(() => p.MainWindowTitle),
                });
            }
        }
        return new { count = list.Count, windows = list };
    }

    private static T SafeGet<T>(Func<T> f)
    {
        try { return f(); } catch { return default!; }
    }

    private object AppsLaunch(Request req)
    {
        var target = GetString(req, "target");
        var args = GetStringOpt(req, "args", "");
        var proc = Process.Start(new ProcessStartInfo(target, args) { UseShellExecute = true });
        return new { target, pid = proc?.Id };
    }

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    private static Process FindWindowProcess(Request req)
    {
        var pid = GetInt(req, "pid", 0);
        var namePart = GetStringOpt(req, "name", "");
        var titlePart = GetStringOpt(req, "title", "");
        foreach (var p in Process.GetProcesses())
        {
            try
            {
                if (pid != 0 && p.Id == pid) return p;
                if (pid == 0 && p.MainWindowHandle != IntPtr.Zero)
                {
                    if (!string.IsNullOrEmpty(namePart) &&
                        p.ProcessName.Contains(namePart, StringComparison.OrdinalIgnoreCase)) return p;
                    if (!string.IsNullOrEmpty(titlePart) &&
                        p.MainWindowTitle.Contains(titlePart, StringComparison.OrdinalIgnoreCase)) return p;
                }
            }
            catch { }
        }
        throw new BridgeException("no matching window/process found");
    }

    private object AppsFocus(Request req)
    {
        using var p = FindWindowProcess(req);
        ShowWindow(p.MainWindowHandle, 9); // SW_RESTORE
        SetForegroundWindow(p.MainWindowHandle);
        return new { pid = p.Id, title = SafeGet(() => p.MainWindowTitle), focused = true };
    }

    private object AppsClose(Request req)
    {
        using var p = FindWindowProcess(req);
        var ok = p.CloseMainWindow();
        return new { pid = p.Id, closeRequested = ok };
    }

    private object AppsKill(Request req)
    {
        RequireConfirm(req, "kill process");
        using var p = FindWindowProcess(req);
        var name = SafeGet(() => p.ProcessName);
        p.Kill(entireProcessTree: false);
        return new { pid = p.Id, name, killed = true };
    }

    // ---------- Screen ----------

    private object ScreenShot()
    {
        var bounds = SystemInformation.VirtualScreen;
        using var bmp = new Bitmap(bounds.Width, bounds.Height);
        using (var g = Graphics.FromImage(bmp))
        {
            g.CopyFromScreen(bounds.Left, bounds.Top, 0, 0, bounds.Size);
        }
        using var ms = new MemoryStream();
        bmp.Save(ms, ImageFormat.Png);
        return new
        {
            width = bounds.Width,
            height = bounds.Height,
            pngBase64 = Convert.ToBase64String(ms.ToArray()),
        };
    }

    // ---------- UI automation ----------

    private object UiWindows()
    {
        var list = new List<object>();
        foreach (var el in AutomationElement.RootElement.FindAll(
            TreeScope.Children, Condition.TrueCondition).Cast<AutomationElement>())
        {
            try
            {
                list.Add(new
                {
                    name = el.Current.Name,
                    className = el.Current.ClassName,
                    pid = el.Current.ProcessId,
                    automationId = el.Current.AutomationId,
                });
            }
            catch { }
        }
        return new { count = list.Count, windows = list };
    }

    private static AutomationElement FindWindow(Request req)
    {
        var titlePart = GetStringOpt(req, "title", "");
        var namePart = GetStringOpt(req, "name", "");
        var wanted = !string.IsNullOrEmpty(titlePart) ? titlePart : namePart;
        if (string.IsNullOrEmpty(wanted)) throw new BridgeException("ui: give a window \"title\" (substring)");
        foreach (var el in AutomationElement.RootElement.FindAll(
            TreeScope.Children, Condition.TrueCondition).Cast<AutomationElement>())
        {
            try
            {
                if (el.Current.Name.Contains(wanted, StringComparison.OrdinalIgnoreCase))
                {
                    return el;
                }
            }
            catch { }
        }
        throw new BridgeException("window not found: " + wanted);
    }

    private static AutomationElement? FindByName(AutomationElement root, string name, int maxNodes = 4000)
    {
        var walker = TreeWalker.ControlViewWalker;
        var queue = new Queue<(AutomationElement el, int depth)>();
        queue.Enqueue((root, 0));
        var seen = 0;
        while (queue.Count > 0 && seen < maxNodes)
        {
            var (el, depth) = queue.Dequeue();
            seen++;
            try
            {
                if (!ReferenceEquals(el, root) &&
                    el.Current.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                {
                    return el;
                }
                if (depth < 12)
                {
                    var child = walker.GetFirstChild(el);
                    while (child is not null)
                    {
                        queue.Enqueue((child, depth + 1));
                        child = walker.GetNextSibling(child);
                    }
                }
            }
            catch { }
        }
        return null;
    }

    private object UiTree(Request req)
    {
        var window = FindWindow(req);
        var maxNodes = GetInt(req, "max", 300);
        var sb = new StringBuilder();
        var count = 0;
        void Walk(AutomationElement el, int depth)
        {
            if (count >= maxNodes) return;
            count++;
            try
            {
                var c = el.Current;
                sb.Append(new string(' ', depth * 2))
                  .Append(c.ControlType.ProgrammaticName.Replace("ControlType.", ""))
                  .Append(" | ").Append(c.Name)
                  .Append(" | id=").Append(c.AutomationId)
                  .Append(" | class=").AppendLine(c.ClassName);
            }
            catch { return; }
            var walker = TreeWalker.ControlViewWalker;
            var child = walker.GetFirstChild(el);
            while (child is not null && count < maxNodes)
            {
                Walk(child, depth + 1);
                child = walker.GetNextSibling(child);
            }
        }
        Walk(window, 0);
        return new { nodes = count, tree = sb.ToString() };
    }

    [DllImport("user32.dll")]
    private static extern void mouse_event(uint flags, uint dx, uint dy, uint data, UIntPtr extra);

    private object UiClick(Request req)
    {
        var window = FindWindow(req);
        var name = GetString(req, "name");
        var el = FindByName(window, name)
            ?? throw new BridgeException("element not found in window: " + name);
        try
        {
            if (el.TryGetCurrentPattern(InvokePattern.Pattern, out var inv))
            {
                ((InvokePattern)inv).Invoke();
                return new { clicked = name, via = "invoke" };
            }
            if (el.TryGetCurrentPattern(TogglePattern.Pattern, out var tog))
            {
                ((TogglePattern)tog).Toggle();
                return new { clicked = name, via = "toggle" };
            }
            if (el.TryGetCurrentPattern(SelectionItemPattern.Pattern, out var sel))
            {
                ((SelectionItemPattern)sel).Select();
                return new { clicked = name, via = "select" };
            }
        }
        catch (BridgeException) { throw; }
        catch { /* fall through to coordinate click */ }

        var rect = el.Current.BoundingRectangle;
        if (rect.IsEmpty) throw new BridgeException("element has no clickable area: " + name);
        var x = (uint)(rect.Left + rect.Width / 2);
        var y = (uint)(rect.Top + rect.Height / 2);
        SetCursorPos((int)x, (int)y);
        mouse_event(0x0002, x, y, 0, UIntPtr.Zero); // left down
        mouse_event(0x0004, x, y, 0, UIntPtr.Zero); // left up
        return new { clicked = name, via = "coordinates", x, y };
    }

    [DllImport("user32.dll")]
    private static extern bool SetCursorPos(int x, int y);

    private object UiSetText(Request req)
    {
        var window = FindWindow(req);
        var name = GetString(req, "name");
        var text = GetString(req, "text");
        var el = FindByName(window, name)
            ?? throw new BridgeException("element not found in window: " + name);
        if (el.TryGetCurrentPattern(ValuePattern.Pattern, out var vp))
        {
            ((ValuePattern)vp).SetValue(text);
            return new { set = name };
        }
        throw new BridgeException("element does not accept text via ValuePattern: " + name);
    }

    private static void OnUiThread(Action action)
    {
        if (UiThreadInvoke is null)
        {
            action();
            return;
        }
        using var done = new ManualResetEventSlim();
        Exception? error = null;
        UiThreadInvoke(() =>
        {
            try { action(); }
            catch (Exception ex) { error = ex; }
            finally { done.Set(); }
        });
        if (!done.Wait(15000))
        {
            throw new BridgeException("UI-thread action timed out");
        }
        if (error is not null) throw new BridgeException(error.Message);
    }

    private object UiType(Request req)
    {
        // Types into the target window after bringing it to the foreground.
        var text = GetString(req, "text");
        using var p = FindWindowProcess(req);
        var handle = p.MainWindowHandle;
        OnUiThread(() =>
        {
            ShowWindow(handle, 9);
            SetForegroundWindow(handle);
            Thread.Sleep(250);
            SendKeys.SendWait(EscapeSendKeys(text));
        });
        return new { typed = text.Length };
    }

    private object UiKey(Request req)
    {
        var keys = GetString(req, "keys");
        using var p = FindWindowProcess(req);
        var handle = p.MainWindowHandle;
        OnUiThread(() =>
        {
            ShowWindow(handle, 9);
            SetForegroundWindow(handle);
            Thread.Sleep(250);
            SendKeys.SendWait(keys); // SendKeys syntax, e.g. "^s", "{ENTER}", "%{F4}"
        });
        return new { sent = keys };
    }

    private static string EscapeSendKeys(string text)
    {
        var sb = new StringBuilder();
        foreach (var ch in text)
        {
            if ("+^%~(){}[]".Contains(ch)) sb.Append('{').Append(ch).Append('}');
            else sb.Append(ch);
        }
        return sb.ToString();
    }

    public void Dispose()
    {
        _stop.Cancel();
        lock (_listenLock)
        {
            foreach (var l in _listeners)
            {
                try { l.Stop(); } catch { }
            }
        }
        Running = false;
    }
}
