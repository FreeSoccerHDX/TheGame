using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Gnomeworks.Net;

// 0.42: a small HTTP/1.1 server for the web administration (no packages, no http.sys URL reservation): one request per
// connection, size and time limits, security headers. Static files and the login run on the connection's thread;
// everything that touches the game is queued and answered by the main thread (WebAdminServer.Pump).

public sealed class WebRequest
{
    public string Method { get; init; } = "GET";
    /// <summary>Path without the query ("/api/status").</summary>
    public string Path { get; init; } = "/";
    public Dictionary<string, string> Query { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> Headers { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public string Body { get; init; } = "";
    public string RemoteIp { get; init; } = "";

    /// <summary>"de" or "en": the language the page (Accept-Language) wants the answer in.</summary>
    public string Language => WebAdminTexts.Language(Header("Accept-Language"));

    public string Header(string name) => Headers.TryGetValue(name, out var v) ? v : null;

    /// <summary>The JSON body (an empty object when there is none or it is not JSON).</summary>
    public JsonElement Json()
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(Body))
            {
                using var doc = JsonDocument.Parse(Body);
                if (doc.RootElement.ValueKind == JsonValueKind.Object) return doc.RootElement.Clone();
            }
        }
        catch (JsonException)
        {
        }
        using var empty = JsonDocument.Parse("{}");
        return empty.RootElement.Clone();
    }
}

public sealed class WebResponse
{
    public int Status { get; init; } = 200;
    public string ContentType { get; init; } = "application/json; charset=utf-8";
    public byte[] Body { get; init; } = Array.Empty<byte>();
    public List<(string Name, string Value)> Headers { get; } = new();

    static readonly JsonSerializerOptions JsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public static WebResponse Json(object value, int status = 200) =>
        new() { Status = status, Body = JsonSerializer.SerializeToUtf8Bytes(value, JsonOptions) };

    /// <summary>{"ok": false, "error": text}</summary>
    public static WebResponse Error(int status, string text) => Json(new { ok = false, error = text }, status);

    /// <summary>{"ok": !error, "message": text}</summary>
    public static WebResponse Done(string text, bool error = false) => Json(new { ok = !error, message = text });

    public static WebResponse Text(string text, string contentType, int status = 200) =>
        new() { Status = status, ContentType = contentType, Body = Encoding.UTF8.GetBytes(text) };
}

public static class WebHttp
{
    public const int MaxHeaderBytes = 16 * 1024;
    public const int MaxBodyBytes = 64 * 1024;

    /// <summary>
    /// Reads one request. Null and a German problem when it is malformed or too large (the caller answers 400/413).
    /// </summary>
    public static WebRequest Read(Stream stream, string remoteIp, out int errorStatus)
    {
        errorStatus = 400;
        var head = new MemoryStream();
        int matched = 0;
        while (true)
        {
            int b = stream.ReadByte();
            if (b < 0) return null;
            head.WriteByte((byte)b);
            if (head.Length > MaxHeaderBytes)
            {
                errorStatus = 431;
                return null;
            }
            matched = b == (matched is 0 or 2 ? '\r' : '\n') ? matched + 1 : b == '\r' ? 1 : 0;
            if (matched == 4) break;
        }
        string text = Encoding.ASCII.GetString(head.GetBuffer(), 0, (int)head.Length - 4);
        var lines = text.Split("\r\n");
        var first = lines[0].Split(' ');
        if (first.Length != 3 || !first[2].StartsWith("HTTP/1.")) return null;
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 1; i < lines.Length; i++)
        {
            int colon = lines[i].IndexOf(':');
            if (colon <= 0) return null;
            string name = lines[i][..colon].Trim(), value = lines[i][(colon + 1)..].Trim();
            if (headers.ContainsKey(name) && name.Equals("Host", StringComparison.OrdinalIgnoreCase)) return null; // two Host headers
            headers[name] = value;
        }
        if (headers.ContainsKey("Transfer-Encoding"))
        {
            errorStatus = 411;
            return null;
        }
        int length = 0;
        if (headers.TryGetValue("Content-Length", out var cl) && (!int.TryParse(cl, NumberStyles.None, CultureInfo.InvariantCulture, out length) || length < 0)) return null;
        if (length > MaxBodyBytes)
        {
            errorStatus = 413;
            return null;
        }
        var body = new byte[length];
        int read = 0;
        while (read < length)
        {
            int n = stream.Read(body, read, length - read);
            if (n <= 0) return null;
            read += n;
        }
        string target = first[1];
        if (!target.StartsWith("/")) return null;
        int q = target.IndexOf('?');
        string path = q < 0 ? target : target[..q];
        var query = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (q >= 0)
        {
            foreach (var pair in target[(q + 1)..].Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                int eq = pair.IndexOf('=');
                string k = Uri.UnescapeDataString(eq < 0 ? pair : pair[..eq]), v = eq < 0 ? "" : Uri.UnescapeDataString(pair[(eq + 1)..].Replace('+', ' '));
                query[k] = v;
            }
        }
        errorStatus = 0;
        return new WebRequest
        {
            Method = first[0].ToUpperInvariant(), Path = Uri.UnescapeDataString(path), Query = query, Headers = headers,
            Body = Encoding.UTF8.GetString(body), RemoteIp = remoteIp ?? "",
        };
    }

    /// <summary>Status line, headers (with the security headers every answer gets) and body.</summary>
    public static byte[] Serialize(WebResponse r)
    {
        var sb = new StringBuilder();
        sb.Append("HTTP/1.1 ").Append(r.Status.ToString(CultureInfo.InvariantCulture)).Append(' ').Append(StatusText(r.Status)).Append("\r\n");
        sb.Append("Content-Type: ").Append(r.ContentType).Append("\r\n");
        sb.Append("Content-Length: ").Append(r.Body.Length.ToString(CultureInfo.InvariantCulture)).Append("\r\n");
        sb.Append("Connection: close\r\n");
        sb.Append("Cache-Control: no-store\r\n");
        sb.Append("X-Content-Type-Options: nosniff\r\n");
        sb.Append("X-Frame-Options: DENY\r\n");
        sb.Append("Referrer-Policy: no-referrer\r\n");
        sb.Append("Cross-Origin-Opener-Policy: same-origin\r\n");
        sb.Append("Cross-Origin-Resource-Policy: same-origin\r\n");
        sb.Append("Content-Security-Policy: default-src 'none'; script-src 'self'; style-src 'self'; img-src 'self'; connect-src 'self'; form-action 'none'; frame-ancestors 'none'; base-uri 'none'\r\n");
        foreach (var (n, v) in r.Headers) sb.Append(n).Append(": ").Append(v.Replace("\r", "").Replace("\n", "")).Append("\r\n");
        sb.Append("\r\n");
        var head = Encoding.ASCII.GetBytes(sb.ToString());
        var all = new byte[head.Length + r.Body.Length];
        head.CopyTo(all, 0);
        r.Body.CopyTo(all, head.Length);
        return all;
    }

    public static string StatusText(int status) => status switch
    {
        200 => "OK", 204 => "No Content", 400 => "Bad Request", 401 => "Unauthorized", 403 => "Forbidden", 404 => "Not Found",
        405 => "Method Not Allowed", 411 => "Length Required", 413 => "Payload Too Large", 415 => "Unsupported Media Type",
        421 => "Misdirected Request", 429 => "Too Many Requests", 431 => "Request Header Fields Too Large",
        500 => "Internal Server Error", 503 => "Service Unavailable", _ => "Status",
    };

    /// <summary>"127.0.0.1", "localhost", "::1" (and empty = the safe default).</summary>
    public static bool IsLoopbackBind(string bind)
    {
        bind = (bind ?? "").Trim().Trim('[', ']');
        if (bind.Length == 0 || bind.Equals("localhost", StringComparison.OrdinalIgnoreCase)) return true;
        return IPAddress.TryParse(bind, out var ip) && IPAddress.IsLoopback(ip);
    }

    public static IPAddress BindAddress(string bind)
    {
        bind = (bind ?? "").Trim().Trim('[', ']');
        if (bind.Length == 0 || bind.Equals("localhost", StringComparison.OrdinalIgnoreCase)) return IPAddress.Loopback;
        if (bind is "*" or "0.0.0.0") return IPAddress.Any;
        if (bind == "::") return IPAddress.IPv6Any;
        return IPAddress.Parse(bind);
    }

    /// <summary>
    /// DNS rebinding guard: a panel on the loopback address answers only to the names of the loopback
    /// (127.0.0.1, localhost, [::1]) with its own port. A panel open to the network accepts any host name.
    /// </summary>
    public static bool HostAllowed(string host, bool loopbackOnly, int port)
    {
        if (string.IsNullOrWhiteSpace(host)) return false;
        if (!loopbackOnly) return true;
        host = host.Trim().ToLowerInvariant();
        string p = port.ToString(CultureInfo.InvariantCulture);
        foreach (var name in new[] { "127.0.0.1", "localhost", "[::1]" })
            if (host == name || host == name + ":" + p) return true;
        return false;
    }

    /// <summary>
    /// A POST comes from the panel's own page: Origin (when sent) names the same host as the Host header, and
    /// Sec-Fetch-Site (when sent) is same-origin. Together with the CSRF token and SameSite=Strict.
    /// </summary>
    public static bool SameOrigin(WebRequest r)
    {
        string site = r.Header("Sec-Fetch-Site");
        if (site != null && site != "same-origin" && site != "none") return false;
        string origin = r.Header("Origin");
        if (origin == null) return true;
        if (!Uri.TryCreate(origin, UriKind.Absolute, out var o)) return false;
        string host = (r.Header("Host") ?? "").Trim().ToLowerInvariant();
        string authority = o.IsDefaultPort ? o.Host : $"{o.Host}:{o.Port.ToString(CultureInfo.InvariantCulture)}";
        if (o.HostNameType == UriHostNameType.IPv6) authority = o.IsDefaultPort ? $"[{o.DnsSafeHost}]" : $"[{o.DnsSafeHost}]:{o.Port.ToString(CultureInfo.InvariantCulture)}";
        return string.Equals(authority, host, StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsJson(WebRequest r) => (r.Header("Content-Type") ?? "").StartsWith("application/json", StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// The listening socket and the request flow of the panel. Routes of <see cref="Handle"/> run on the main thread
/// (<see cref="Pump"/>); login, logout, session and the page itself do not touch the game.
/// </summary>
public sealed class WebAdminServer : IDisposable
{
    sealed class Job
    {
        public WebRequest Request;
        public WebSession Session;
        public readonly TaskCompletionSource<WebResponse> Done = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    public const int MaxConnections = 16;
    public static readonly TimeSpan MainThreadTimeout = TimeSpan.FromSeconds(20);

    readonly WebAdminAuth _auth;
    readonly Func<WebRequest, WebSession, WebResponse> _handle;
    readonly ConcurrentQueue<Job> _jobs = new();
    readonly ConcurrentQueue<string> _log = new();
    readonly SemaphoreSlim _slots = new(MaxConnections);
    readonly object _auditLock = new();
    TcpListener _listener;
    Thread _thread;
    volatile bool _stopped;

    /// <summary>Each line goes to the server log (printed by <see cref="Pump"/> on the main thread).</summary>
    public Action<string> Log { get; set; }
    /// <summary>webadmin.log next to server.json (null = only the server log).</summary>
    public string AuditPath { get; set; }
    /// <summary>Clock of sessions and the rate limit (tests may set their own).</summary>
    public Func<DateTime> Now { get; set; } = () => DateTime.UtcNow;
    public string Bind { get; private set; }
    /// <summary>The port in use (with port 0 the one the system chose).</summary>
    public int Port { get; private set; }
    public bool LoopbackOnly { get; private set; }
    public bool Listening { get; private set; }
    public WebAdminAuth Auth => _auth;

    public WebAdminServer(WebAdminAuth auth, Func<WebRequest, WebSession, WebResponse> handle)
    {
        _auth = auth;
        _handle = handle;
    }

    /// <summary>
    /// Starts the listening thread. The port is taken there; while it is busy (the old process of a restart still
    /// ends) it tries again for <paramref name="retrySeconds"/>. Returns an error text for a bad address, else null.
    /// </summary>
    public string Start(string bind, int port, double retrySeconds = 15)
    {
        IPAddress address;
        try
        {
            address = WebHttp.BindAddress(bind);
        }
        catch (FormatException)
        {
            return $"invalid address '{bind}'";
        }
        Bind = bind;
        Port = port;
        LoopbackOnly = WebHttp.IsLoopbackBind(bind);
        _thread = new Thread(() => Listen(address, port, retrySeconds)) { IsBackground = true, Name = "WebAdmin" };
        _thread.Start();
        return null;
    }

    /// <summary>Waits until the port is open (tests). False on timeout.</summary>
    public bool WaitListening(int ms)
    {
        var end = DateTime.UtcNow.AddMilliseconds(ms);
        while (!Listening && DateTime.UtcNow < end && !_stopped) Thread.Sleep(10);
        return Listening;
    }

    void Listen(IPAddress address, int port, double retrySeconds)
    {
        var end = DateTime.UtcNow.AddSeconds(retrySeconds);
        while (!_stopped)
        {
            try
            {
                var l = new TcpListener(address, port);
                if (OperatingSystem.IsWindows()) l.ExclusiveAddressUse = true; // no second process on the same port
                l.Start(MaxConnections);
                _listener = l;
                Port = ((IPEndPoint)l.LocalEndpoint).Port;
                Listening = true;
                string shown = address.AddressFamily == AddressFamily.InterNetworkV6 ? $"[{address}]" : address.ToString();
                if (address.Equals(IPAddress.Loopback)) shown = "127.0.0.1";
                Enqueue($"[webadmin] listening on http://{shown}:{Port}/{(LoopbackOnly ? " (only this computer)" : " (REACHABLE FROM THE NETWORK: use an SSH tunnel or an HTTPS reverse proxy)")}");
                break;
            }
            catch (SocketException e)
            {
                if (_stopped) return;
                if (DateTime.UtcNow >= end)
                {
                    Enqueue($"[webadmin] cannot listen on {address}:{port}: {e.Message} - web administration off");
                    return;
                }
                Thread.Sleep(500);
            }
        }
        while (!_stopped)
        {
            TcpClient client;
            try
            {
                client = _listener.AcceptTcpClient();
            }
            catch (Exception) when (_stopped)
            {
                return;
            }
            catch (SocketException)
            {
                continue;
            }
            catch (ObjectDisposedException)
            {
                return;
            }
            if (!_slots.Wait(0))
            {
                client.Close(); // too many at once
                continue;
            }
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try { Serve(client); }
                finally { _slots.Release(); }
            });
        }
    }

    void Serve(TcpClient client)
    {
        using (client)
        {
            try
            {
                client.ReceiveTimeout = 5000;
                client.SendTimeout = 5000;
                client.NoDelay = true;
                string ip = (client.Client.RemoteEndPoint as IPEndPoint)?.Address.ToString() ?? "";
                if (ip.StartsWith("::ffff:")) ip = ip[7..];
                var stream = client.GetStream();
                var request = WebHttp.Read(stream, ip, out int status);
                var response = request == null ? WebResponse.Error(status, WebAdminTexts.Get("en", "srv.badRequest")) : Route(request);
                var bytes = WebHttp.Serialize(response);
                stream.Write(bytes, 0, bytes.Length);
                stream.Flush();
            }
            catch (Exception e) when (e is IOException or SocketException or ObjectDisposedException)
            {
                // The browser went away or was too slow: nothing to answer.
            }
        }
    }

    /// <summary>Everything a request can reach. Public for the tests.</summary>
    public WebResponse Route(WebRequest r)
    {
        string lang = r.Language;
        if (!WebHttp.HostAllowed(r.Header("Host"), LoopbackOnly, Port))
            return WebResponse.Error(421, WebAdminTexts.Get(lang, "srv.host", Port));
        if (r.Method == "GET")
        {
            switch (r.Path)
            {
                case "/":
                case "/index.html":
                    return WebResponse.Text(WebAdminPage.Html, "text/html; charset=utf-8");
                case "/app.js":
                    return WebResponse.Text(WebAdminPage.AppJs, "text/javascript; charset=utf-8");
                case "/app.css":
                    return WebResponse.Text(WebAdminPage.Style, "text/css; charset=utf-8");
                case "/favicon.ico":
                    return new WebResponse { Status = 204, ContentType = "image/x-icon" };
            }
        }
        if (!r.Path.StartsWith("/api/")) return WebResponse.Error(404, WebAdminTexts.Get(lang, "srv.notFound"));
        if (r.Method is not ("GET" or "POST")) return WebResponse.Error(405, WebAdminTexts.Get(lang, "srv.method"));
        if (r.Method == "POST")
        {
            if (!WebHttp.SameOrigin(r))
            {
                Audit(r.RemoteIp, $"refused {r.Path}: request from another site");
                return WebResponse.Error(403, WebAdminTexts.Get(lang, "srv.origin"));
            }
            if (!WebHttp.IsJson(r)) return WebResponse.Error(415, WebAdminTexts.Get(lang, "srv.json"));
        }
        var now = Now();
        if (r.Path == "/api/login" && r.Method == "POST") return Login(r, now);
        var session = _auth.Validate(r.Header("Cookie"), now);
        if (session == null) return WebResponse.Error(401, WebAdminTexts.Get(lang, "srv.noSession"));
        if (r.Path == "/api/session" && r.Method == "GET") return WebResponse.Json(new { ok = true, csrf = session.Csrf, via = session.Via });
        if (r.Method == "POST" && !WebAdminAuth.CheckCsrf(session, r.Header("X-CSRF-Token")))
        {
            Audit(r.RemoteIp, $"refused {r.Path}: missing or wrong CSRF token");
            return WebResponse.Error(403, WebAdminTexts.Get(lang, "srv.csrf"));
        }
        if (r.Path == "/api/logout" && r.Method == "POST")
        {
            _auth.Logout(session.Id);
            Audit(r.RemoteIp, "logout");
            var bye = WebResponse.Done(WebAdminTexts.Get(lang, "srv.loggedOut"));
            bye.Headers.Add(("Set-Cookie", WebAdminAuth.ClearCookie()));
            return bye;
        }
        return OnMainThread(r, session);
    }

    WebResponse Login(WebRequest r, DateTime now)
    {
        string secret = null;
        var json = r.Json();
        if (json.TryGetProperty("secret", out var s) && s.ValueKind == JsonValueKind.String) secret = s.GetString();
        var result = _auth.Login(r.RemoteIp, secret, now);
        switch (result.Outcome)
        {
            case LoginOutcome.Ok:
            {
                Audit(r.RemoteIp, $"login ok ({result.Session.Via})");
                var ok = WebResponse.Json(new { ok = true, csrf = result.Session.Csrf, via = result.Session.Via });
                bool secure = string.Equals(r.Header("X-Forwarded-Proto"), "https", StringComparison.OrdinalIgnoreCase);
                ok.Headers.Add(("Set-Cookie", _auth.SetCookie(result.Session, secure)));
                return ok;
            }
            case LoginOutcome.Locked:
            {
                Audit(r.RemoteIp, $"login refused: locked for {result.RetryAfterSeconds} s after too many failures");
                var locked = WebResponse.Error(429, WebAdminTexts.Get(r.Language, "srv.locked", result.RetryAfterSeconds));
                locked.Headers.Add(("Retry-After", result.RetryAfterSeconds.ToString(CultureInfo.InvariantCulture)));
                return locked;
            }
            default:
                Audit(r.RemoteIp, "login failed: wrong token or password");
                return WebResponse.Error(401, WebAdminTexts.Get(r.Language, "srv.wrongSecret"));
        }
    }

    WebResponse OnMainThread(WebRequest r, WebSession session)
    {
        if (_stopped) return WebResponse.Error(503, WebAdminTexts.Get(r.Language, "srv.ending"));
        var job = new Job { Request = r, Session = session };
        _jobs.Enqueue(job);
        if (!job.Done.Task.Wait(MainThreadTimeout)) return WebResponse.Error(503, WebAdminTexts.Get(r.Language, "srv.busy"));
        return job.Done.Task.Result;
    }

    /// <summary>Main thread, every frame: answers queued requests and prints the log lines.</summary>
    public void Pump(int maxJobs = 16)
    {
        while (_log.TryDequeue(out var line)) Log?.Invoke(line);
        for (int i = 0; i < maxJobs && _jobs.TryDequeue(out var job); i++)
        {
            WebResponse resp;
            try
            {
                resp = _handle(job.Request, job.Session) ?? WebResponse.Error(404, WebAdminTexts.Get(job.Request.Language, "srv.notFound"));
            }
            catch (Exception e)
            {
                Enqueue($"[webadmin] {job.Request.Path} failed: {e.GetType().Name}: {e.Message}");
                resp = WebResponse.Error(500, WebAdminTexts.Get(job.Request.Language, "srv.internal", e.Message));
            }
            job.Done.TrySetResult(resp);
        }
        while (_log.TryDequeue(out var line)) Log?.Invoke(line);
    }

    void Enqueue(string line) => _log.Enqueue(line);

    /// <summary>One line in webadmin.log and the server log: time, address, what happened.</summary>
    public void Audit(string ip, string text)
    {
        text = (text ?? "").Replace('\r', ' ').Replace('\n', ' ');
        Enqueue($"[webadmin] audit {ip}: {text}");
        if (string.IsNullOrEmpty(AuditPath)) return;
        string line = $"{Now():yyyy-MM-dd HH:mm:ss}Z {ip} {text}{Environment.NewLine}";
        lock (_auditLock)
        {
            try { File.AppendAllText(AuditPath, line, new UTF8Encoding(false)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Enqueue($"[webadmin] cannot write {AuditPath}: {e.Message}"); }
        }
    }

    /// <summary>The last lines of webadmin.log.</summary>
    public List<string> AuditTail(int count)
    {
        var list = new List<string>();
        if (string.IsNullOrEmpty(AuditPath)) return list;
        lock (_auditLock)
        {
            try
            {
                if (!File.Exists(AuditPath)) return list;
                var all = File.ReadAllLines(AuditPath);
                for (int i = Math.Max(0, all.Length - count); i < all.Length; i++) list.Add(all[i]);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                list.Add("(" + e.Message + ")");
            }
        }
        return list;
    }

    public void Stop()
    {
        if (_stopped) return;
        _stopped = true;
        Listening = false;
        try { _listener?.Stop(); } catch (SocketException) { }
        while (_jobs.TryDequeue(out var job)) job.Done.TrySetResult(WebResponse.Error(503, WebAdminTexts.Get(job.Request.Language, "srv.ending")));
    }

    public void Dispose() => Stop();
}
