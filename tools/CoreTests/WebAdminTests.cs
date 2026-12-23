using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>0.42: web administration of the dedicated server – secrets, login, sessions, CSRF, rate limit, HTTP parsing and routing.</summary>
public static class WebAdminTests
{
    public static void Register(Action<string, Action> add)
    {
        add("webadmin: a token is made once, a plain password in server.json becomes a hash, the section survives a round trip", Secrets);
        add("webadmin: token and password log in, wrong ones do not; cookie is HttpOnly + SameSite=Strict; sessions expire", Sessions);
        add("webadmin: CSRF token of the session is required and compared exactly", Csrf);
        add("webadmin: 5 failed logins lock the address (even for the right token), other addresses still work, locks grow", RateLimit);
        add("webadmin: HTTP parsing with size limits; Host and Origin checks", Parsing);
        add("webadmin: real socket – page, login wrong/right, 401 without session, 403 without CSRF or from another site, 421 for a foreign host, audit log", EndToEnd);
        add("webadmin: German and English have the same texts and placeholders, every key in use exists, no text stands in the code", Languages);
        add("webadmin: language from Accept-Language; inserted names stay as they are", LanguageChoice);
    }

    static void Languages()
    {
        foreach (var (key, (german, english)) in WebAdminTexts.All)
        {
            Assert.True(Regex.IsMatch(key, "^[a-z]+\\.[a-zA-Z]+$"), "key " + key);
            Assert.False(string.IsNullOrWhiteSpace(german) || string.IsNullOrWhiteSpace(english), key + ": empty text");
            string Holes(string text) => string.Join(" ", Regex.Matches(text, "\\{[^}]*\\}").Select(m => m.Value).Order(StringComparer.Ordinal));
            Assert.Equal(Holes(german), Holes(english), key + ": placeholders");
            Assert.True(Regex.IsMatch(Holes(german), "^(\\{\\d\\} ?)*$"), key + ": only {0}, {1} …");
            Assert.Equal(german.Count(c => c == '`'), english.Count(c => c == '`'), key + ": code marks");
            Assert.True(german.Count(c => c == '`') % 2 == 0, key + ": pairs of code marks");
            Assert.False(Regex.IsMatch(english, "[äöüßÄÖÜ„]") && key != "perms.groupHint", key + ": German left in the English text");
            Assert.False(german.Contains('<') || english.Contains('<'), key + ": texts are not HTML");
        }

        using var json = System.Text.Json.JsonDocument.Parse(WebAdminTexts.PageJson());
        var de = json.RootElement.GetProperty("de").EnumerateObject().Select(t => t.Name).ToList();
        var en = json.RootElement.GetProperty("en").EnumerateObject().Select(t => t.Name).ToList();
        Assert.True(de.Count > 100 && de.SequenceEqual(en), "the page gets the same keys in both languages");
        Assert.False(de.Any(k => k.StartsWith(WebAdminTexts.ServerPrefix)), "answers of the server do not go to the page");

        // Every key named in the code exists, and every text is used somewhere.
        string root = Path.GetDirectoryName(Program.DataFolder);
        string server = File.ReadAllText(Path.Combine(root, "src", "Main", "MainWebAdmin.cs")) + File.ReadAllText(Path.Combine(root, "src", "Net", "WebAdminHttp.cs"));
        string page = WebAdminPage.Html + WebAdminPage.Script;
        string areas = string.Join("|", WebAdminTexts.All.Keys.Select(k => k.Split('.')[0]).Distinct());
        var used = Regex.Matches(page + server, "[\"']((?:" + areas + ")\\.[a-zA-Z]+)[\"']").Select(m => m.Groups[1].Value).Where(k => k != "server.json").ToHashSet();
        Assert.Equal("", string.Join(", ", used.Where(k => !WebAdminTexts.All.ContainsKey(k))), "keys without a text");
        Assert.Equal("", string.Join(", ", WebAdminTexts.All.Keys.Where(k => !used.Contains(k))), "texts nobody uses");
        foreach (Match m in Regex.Matches(page, "[\"'](srv\\.[a-zA-Z]+)[\"']")) Assert.True(false, "the page has no text for " + m.Value);

        Assert.False(Regex.IsMatch(page.Replace("Deutsch", ""), "[äöüßÄÖÜ„]"), "a German text stands in the page itself");
        Assert.False(Regex.IsMatch(server, "(Done|Error)\\((\\d+, )?\\$?\""), "an answer without WebAdminTexts");
        Assert.True(WebAdminPage.AppJs.Contains("const TEXTS = {\"de\":{") && !WebAdminPage.AppJs.Contains("__TEXTS__"), "app.js carries the texts");
        Assert.False(WebAdminPage.AppJs.Contains("innerHTML") || WebAdminPage.AppJs.Contains("insertAdjacentHTML") || WebAdminPage.AppJs.Contains("http://") || WebAdminPage.AppJs.Contains("https://"), "text only, nothing from outside");
    }

    static void LanguageChoice()
    {
        foreach (var (header, want) in new[] { (null, "de"), ("", "de"), ("de", "de"), ("de-AT,de;q=0.9,en;q=0.8", "de"), ("en-US,en;q=0.9,de;q=0.8", "en"), ("fr-FR, de;q=0.5", "de"), ("fr", "en"), ("*", "en"), ("deu", "en"), ("<script>", "en") })
            Assert.Equal(want, WebAdminTexts.Language(header), "Accept-Language: " + header);
        Assert.Equal("Eine Welt „{1} <b>Holz</b>“ gibt es schon.", WebAdminTexts.Get("de", "srv.worldExists", "{1} <b>Holz</b>", "x"), "a name is inserted untouched");
        Assert.Equal("There already is a world “Holz”.", WebAdminTexts.Get("en", "srv.worldExists", "Holz"), "English");
        Assert.Equal("World “{3}” created (2000 × 3000 m, Continent).", WebAdminTexts.Get("en", "srv.worldCreated", "{3}", 2000, 3000, "Continent"), "one pass, numbers plain");
    }

    static void Secrets()
    {
        var s = new WebAdminSettings { Password = "geheim-und-lang" };
        s.Normalize();
        Assert.Equal("127.0.0.1", s.Bind, "loopback is the default");
        Assert.True(s.EnsureSecrets(out bool made) && made, "first start makes a token");
        Assert.True(s.Token.Length == 32 && s.Token.All(c => "0123456789abcdef".Contains(c)), "token is 32 hex characters");
        Assert.True(s.Password == null && s.PasswordHash.StartsWith("pbkdf2-sha256$"), "plain password replaced by its hash");
        Assert.True(WebSecrets.VerifyPassword("geheim-und-lang", s.PasswordHash), "hash verifies");
        Assert.False(WebSecrets.VerifyPassword("geheim-und-lanG", s.PasswordHash), "wrong password");
        Assert.False(WebSecrets.VerifyPassword("x", "pbkdf2-sha256$5$broken"), "malformed hash");
        string token = s.Token;
        Assert.False(s.EnsureSecrets(out made) || made, "second start keeps everything");
        Assert.Equal(token, s.Token, "token kept");
        Assert.True(WebSecrets.NewToken() != WebSecrets.NewToken(), "tokens differ");

        string path = Path.Combine(Program.NewTempFolder("webadmin"), "server.json");
        var cfg = new ServerConfig();
        cfg.WebAdmin = s;
        cfg.Save(path);
        string text = File.ReadAllText(path);
        Assert.True(text.Contains("\"webAdmin\"") && text.Contains(token) && !text.Contains("geheim"), "server.json holds the token and only the hash");
        var back = ServerConfig.Load(path, out string err);
        Assert.True(err == null && back.WebAdmin.Token == token && back.WebAdmin.Port == WebAdminSettings.DefaultPort, "round trip");
        File.WriteAllText(path, "{ \"name\": \"x\" }");
        var old = ServerConfig.Load(path, out _);
        Assert.True(old.WebAdmin != null && old.WebAdmin.Enabled && old.WebAdmin.Bind == "127.0.0.1", "missing section = defaults (local only)");
    }

    static WebAdminSettings Settings(string password = null)
    {
        var s = new WebAdminSettings { Password = password };
        s.Normalize();
        s.EnsureSecrets(out _);
        return s;
    }

    static void Sessions()
    {
        var s = Settings("ein-langes-passwort");
        var auth = new WebAdminAuth(s);
        var t0 = new DateTime(2026, 12, 15, 10, 0, 0, DateTimeKind.Utc);
        Assert.Equal(LoginOutcome.Wrong, auth.Login("1.2.3.4", "falsch", t0).Outcome, "wrong secret");
        Assert.Equal(LoginOutcome.Wrong, auth.Login("1.2.3.4", "", t0).Outcome, "empty secret");
        var byToken = auth.Login("1.2.3.4", s.Token, t0);
        Assert.True(byToken.Outcome == LoginOutcome.Ok && byToken.Session.Via == "Token", "token logs in");
        var byPw = auth.Login("1.2.3.4", "ein-langes-passwort", t0);
        Assert.True(byPw.Outcome == LoginOutcome.Ok && byPw.Session.Via == "Passwort", "password logs in");
        string cookie = auth.SetCookie(byToken.Session, false);
        Assert.True(cookie.Contains("HttpOnly") && cookie.Contains("SameSite=Strict") && cookie.Contains("Path=/") && !cookie.Contains(s.Token), "cookie flags, no token in it");
        Assert.True(auth.SetCookie(byToken.Session, true).EndsWith("; Secure"), "Secure behind HTTPS");
        string header = "foo=1; " + WebAdminAuth.CookieName + "=" + byToken.Session.Id + "; bar=2";
        Assert.True(auth.Validate(header, t0.AddMinutes(30))?.Id == byToken.Session.Id, "session found by cookie");
        Assert.True(auth.Validate(header, t0.AddMinutes(85)) != null, "use keeps it alive (idle 55 min)");
        Assert.True(auth.Validate(header, t0.AddMinutes(85 + 61)) == null, "61 min idle ends it");
        Assert.True(auth.Validate(WebAdminAuth.CookieName + "=nichtda", t0) == null, "unknown id");
        Assert.True(auth.Validate(null, t0) == null, "no cookie");
        var a = auth.Login("5.5.5.5", s.Token, t0).Session;
        string ha = WebAdminAuth.CookieName + "=" + a.Id;
        for (int m = 50; m < 12 * 60; m += 50) Assert.True(auth.Validate(ha, t0.AddMinutes(m)) != null, "active session at " + m);
        Assert.True(auth.Validate(ha, t0.AddHours(12).AddMinutes(1)) == null, "12 h after the login it ends anyway");
        var b = auth.Login("5.5.5.5", s.Token, t0).Session;
        auth.Logout(b.Id);
        Assert.True(auth.Validate(WebAdminAuth.CookieName + "=" + b.Id, t0) == null, "logout ends it");
        var c1 = auth.Login("5.5.5.5", s.Token, t0).Session;
        var c2 = auth.Login("5.5.5.5", s.Token, t0).Session;
        auth.LogoutAll(c1.Id);
        Assert.True(auth.Validate(WebAdminAuth.CookieName + "=" + c1.Id, t0) != null && auth.Validate(WebAdminAuth.CookieName + "=" + c2.Id, t0) == null, "LogoutAll keeps only the current one");
        for (int i = 0; i < WebAdminAuth.MaxSessions + 5; i++) auth.Login("6.6.6.6", s.Token, t0.AddSeconds(i));
        Assert.True(auth.SessionCount <= WebAdminAuth.MaxSessions, "session count is limited");
    }

    static void Csrf()
    {
        var s = Settings();
        var auth = new WebAdminAuth(s);
        var sess = auth.Login("1.1.1.1", s.Token, DateTime.UtcNow).Session;
        Assert.True(WebAdminAuth.CheckCsrf(sess, sess.Csrf), "own token passes");
        Assert.False(WebAdminAuth.CheckCsrf(sess, null), "missing header");
        Assert.False(WebAdminAuth.CheckCsrf(sess, ""), "empty header");
        Assert.False(WebAdminAuth.CheckCsrf(sess, sess.Csrf[..^1]), "shortened token");
        Assert.False(WebAdminAuth.CheckCsrf(sess, sess.Id), "session id is not the CSRF token");
        Assert.False(WebAdminAuth.CheckCsrf(null, sess.Csrf), "no session");
        var other = auth.Login("1.1.1.1", s.Token, DateTime.UtcNow).Session;
        Assert.False(WebAdminAuth.CheckCsrf(sess, other.Csrf), "another session's token");
    }

    static void RateLimit()
    {
        var s = Settings();
        var auth = new WebAdminAuth(s);
        var t = new DateTime(2026, 12, 15, 10, 0, 0, DateTimeKind.Utc);
        for (int i = 1; i < WebAdminAuth.MaxFailures; i++) Assert.Equal(LoginOutcome.Wrong, auth.Login("9.9.9.9", "nein" + i, t.AddSeconds(i)).Outcome, "failure " + i);
        var locked = auth.Login("9.9.9.9", "nein", t.AddSeconds(5));
        Assert.True(locked.Outcome == LoginOutcome.Locked && locked.RetryAfterSeconds == 60, "5th failure locks for 60 s");
        Assert.Equal(LoginOutcome.Locked, auth.Login("9.9.9.9", s.Token, t.AddSeconds(30)).Outcome, "even the right token is refused while locked");
        Assert.Equal(LoginOutcome.Ok, auth.Login("8.8.8.8", s.Token, t.AddSeconds(30)).Outcome, "another address is not locked");
        Assert.Equal(LoginOutcome.Ok, auth.Login("9.9.9.9", s.Token, t.AddSeconds(66)).Outcome, "after the lock the right token works");
        for (int i = 0; i < WebAdminAuth.MaxFailures - 1; i++) auth.Login("7.7.7.7", "x", t.AddSeconds(i));
        var second = auth.Login("7.7.7.7", "x", t.AddSeconds(10));
        Assert.Equal(60, second.RetryAfterSeconds, "first lock 1 min");
        for (int i = 0; i < WebAdminAuth.MaxFailures; i++) second = auth.Login("7.7.7.7", "x", t.AddSeconds(80 + i));
        Assert.True(second.Outcome == LoginOutcome.Locked && second.RetryAfterSeconds == 120, $"second lock 2 min, got {second.RetryAfterSeconds}");
        // Failures spread over more than 10 minutes do not add up.
        for (int i = 0; i < 8; i++) Assert.Equal(LoginOutcome.Wrong, auth.Login("6.6.6.6", "x", t.AddMinutes(i * 3)).Outcome, "slow failure " + i);
    }

    static WebRequest Parse(string raw, out int status) =>
        WebHttp.Read(new MemoryStream(Encoding.UTF8.GetBytes(raw)), "127.0.0.1", out status);

    static void Parsing()
    {
        var r = Parse("POST /api/kick?x=1&y=a%20b HTTP/1.1\r\nHost: 127.0.0.1:7780\r\nContent-Type: application/json\r\nContent-Length: 13\r\n\r\n{\"netId\": 5 }", out int st);
        Assert.True(r != null && st == 0 && r.Method == "POST" && r.Path == "/api/kick" && r.Query["y"] == "a b" && r.Header("content-type") == "application/json", "request line, query, headers");
        Assert.Equal(5, r.Json().GetProperty("netId").GetInt32(), "JSON body");
        Assert.True(Parse("GET / HTTP/1.1\r\nHost: a\r\nContent-Length: 99999999\r\n\r\n", out st) == null && st == 413, "too large body");
        Assert.True(Parse("GET / HTTP/1.1\r\nHost: a\r\nX: " + new string('a', 20000) + "\r\n\r\n", out st) == null && st == 431, "too large header");
        Assert.True(Parse("POST / HTTP/1.1\r\nHost: a\r\nTransfer-Encoding: chunked\r\n\r\n", out st) == null && st == 411, "chunked refused");
        Assert.True(Parse("hallo\r\n\r\n", out _) == null, "garbage");
        Assert.True(Parse("GET / HTTP/1.1\r\nHost: a\r\nHost: b\r\n\r\n", out _) == null, "two Host headers");
        Assert.True(Parse("GET http://x/ HTTP/1.1\r\nHost: a\r\n\r\n", out _) == null, "absolute target refused");

        Assert.True(WebHttp.HostAllowed("127.0.0.1:7780", true, 7780) && WebHttp.HostAllowed("localhost:7780", true, 7780) && WebHttp.HostAllowed("[::1]:7780", true, 7780), "loopback names");
        Assert.False(WebHttp.HostAllowed("evil.example:7780", true, 7780), "DNS rebinding name refused");
        Assert.False(WebHttp.HostAllowed("127.0.0.1:9999", true, 7780), "other port refused");
        Assert.False(WebHttp.HostAllowed(null, true, 7780), "missing Host");
        Assert.True(WebHttp.HostAllowed("server.example:7780", false, 7780), "open panel: any name");
        Assert.True(WebHttp.IsLoopbackBind("127.0.0.1") && WebHttp.IsLoopbackBind("") && WebHttp.IsLoopbackBind("::1") && !WebHttp.IsLoopbackBind("0.0.0.0"), "loopback binds");

        WebRequest Req(params (string, string)[] h)
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["Host"] = "127.0.0.1:7780" };
            foreach (var (k, v) in h) d[k] = v;
            return new WebRequest { Method = "POST", Path = "/api/x", Headers = d };
        }
        Assert.True(WebHttp.SameOrigin(Req()), "no Origin (curl)");
        Assert.True(WebHttp.SameOrigin(Req(("Origin", "http://127.0.0.1:7780"), ("Sec-Fetch-Site", "same-origin"))), "own page");
        Assert.False(WebHttp.SameOrigin(Req(("Origin", "http://evil.example"))), "foreign Origin");
        Assert.False(WebHttp.SameOrigin(Req(("Origin", "http://127.0.0.1:7781"))), "other port");
        Assert.False(WebHttp.SameOrigin(Req(("Sec-Fetch-Site", "cross-site"))), "cross-site fetch");
        Assert.False(WebHttp.SameOrigin(Req(("Origin", "null"))), "opaque origin");

        foreach (var text in new[] { WebAdminPage.Html, WebAdminPage.Script, WebAdminPage.Style })
            Assert.False(text.Contains("http://") || text.Contains("https://") || text.Contains("//cdn"), "the page loads nothing from outside");
        Assert.False(WebAdminPage.Script.Contains("innerHTML"), "the script never builds HTML from text");
        var bytes = Encoding.ASCII.GetString(WebHttp.Serialize(WebResponse.Text("x", "text/plain")));
        Assert.True(bytes.Contains("Content-Security-Policy: default-src 'none'") && bytes.Contains("X-Frame-Options: DENY") && bytes.Contains("Cache-Control: no-store"), "security headers");
    }

    static (int Status, string Head, string Body) Send(int port, string method, string path, string body = null, string host = null, params string[] headers)
    {
        using var c = new TcpClient("127.0.0.1", port);
        c.ReceiveTimeout = 10000;
        var sb = new StringBuilder($"{method} {path} HTTP/1.1\r\nHost: {host ?? "127.0.0.1:" + port}\r\n");
        foreach (var h in headers) sb.Append(h).Append("\r\n");
        byte[] b = Encoding.UTF8.GetBytes(body ?? "");
        if (body != null) sb.Append("Content-Type: application/json\r\nContent-Length: ").Append(b.Length).Append("\r\n");
        sb.Append("\r\n");
        var s = c.GetStream();
        var head = Encoding.ASCII.GetBytes(sb.ToString());
        s.Write(head, 0, head.Length);
        s.Write(b, 0, b.Length);
        var ms = new MemoryStream();
        s.CopyTo(ms);
        string all = Encoding.UTF8.GetString(ms.ToArray());
        int split = all.IndexOf("\r\n\r\n", StringComparison.Ordinal);
        string h2 = split < 0 ? all : all[..split];
        int status = int.Parse(h2.Split(' ')[1]);
        return (status, h2, split < 0 ? "" : all[(split + 4)..]);
    }

    static void EndToEnd()
    {
        var s = Settings();
        string folder = Program.NewTempFolder("webadmin_e2e");
        var handled = new List<string>();
        int mainThread = -1;
        var server = new WebAdminServer(new WebAdminAuth(s), (r, sess) =>
        {
            handled.Add(r.Method + " " + r.Path);
            mainThread = Environment.CurrentManagedThreadId;
            return r.Path == "/api/status" ? WebResponse.Json(new { ok = true, players = 1 }) : WebResponse.Done("gekickt");
        }) { AuditPath = Path.Combine(folder, "webadmin.log") };
        Assert.True(server.Start("127.0.0.1", 0) == null && server.WaitListening(5000), "listening");
        int port = server.Port;
        bool stop = false;
        int pumpThread = 0;
        var pump = new Thread(() =>
        {
            pumpThread = Environment.CurrentManagedThreadId;
            while (!Volatile.Read(ref stop)) { server.Pump(); Thread.Sleep(5); }
        }) { IsBackground = true };
        pump.Start();
        try
        {
            var page = Send(port, "GET", "/");
            Assert.True(page.Status == 200 && page.Body.Contains("page.heading") && page.Head.Contains("Content-Security-Policy"), "page served");
            var script = Send(port, "GET", "/app.js");
            Assert.True(script.Status == 200 && script.Body.Contains("Server administration") && script.Body.Contains("Server-Verwaltung"), "script served with both languages");
            Assert.True(Send(port, "GET", "/api/status").Body.Contains("Nicht angemeldet.") && Send(port, "GET", "/api/status", null, null, "Accept-Language: en").Body.Contains("Not logged in."), "answers in the language of the request");
            Assert.Equal(401, Send(port, "GET", "/api/status").Status, "no session: 401");
            Assert.Equal(421, Send(port, "GET", "/", host: "evil.example:" + port).Status, "foreign Host: 421");
            var wrong = Send(port, "POST", "/api/login", "{\"secret\":\"falsch\"}");
            Assert.True(wrong.Status == 401 && !wrong.Head.Contains("Set-Cookie"), "wrong token: 401 without cookie");
            Assert.Equal(415, Send(port, "POST", "/api/login", null).Status, "login without JSON");
            var ok = Send(port, "POST", "/api/login", "{\"secret\":\"" + s.Token + "\"}");
            Assert.True(ok.Status == 200 && ok.Head.Contains("Set-Cookie: gw_admin=") && ok.Head.Contains("HttpOnly") && ok.Head.Contains("SameSite=Strict"), "login sets the cookie");
            string id = ok.Head.Split("gw_admin=")[1].Split(';')[0];
            string csrf = System.Text.Json.JsonDocument.Parse(ok.Body).RootElement.GetProperty("csrf").GetString();
            string cookie = "Cookie: gw_admin=" + id;
            var status = Send(port, "GET", "/api/status", null, null, cookie);
            Assert.True(status.Status == 200 && status.Body.Contains("\"players\":1"), "status with the session");
            Assert.True(mainThread == pumpThread && mainThread != -1, "routes run on the pumping (main) thread");
            Assert.Equal(403, Send(port, "POST", "/api/kick", "{\"netId\":5}", null, cookie).Status, "POST without CSRF: 403");
            Assert.Equal(403, Send(port, "POST", "/api/kick", "{\"netId\":5}", null, cookie, "X-CSRF-Token: falsch").Status, "wrong CSRF: 403");
            Assert.Equal(403, Send(port, "POST", "/api/kick", "{\"netId\":5}", null, cookie, "X-CSRF-Token: " + csrf, "Origin: http://evil.example").Status, "foreign Origin: 403");
            Assert.False(handled.Contains("POST /api/kick"), "refused requests never reach the game");
            var kick = Send(port, "POST", "/api/kick", "{\"netId\":5}", null, cookie, "X-CSRF-Token: " + csrf, "Origin: http://127.0.0.1:" + port);
            Assert.True(kick.Status == 200 && kick.Body.Contains("gekickt") && handled.Contains("POST /api/kick"), "kick with CSRF reaches the game");
            Assert.Equal(200, Send(port, "POST", "/api/logout", "{}", null, cookie, "X-CSRF-Token: " + csrf).Status, "logout");
            Assert.Equal(401, Send(port, "GET", "/api/status", null, null, cookie).Status, "after logout: 401");
            string audit = File.ReadAllText(server.AuditPath);
            Assert.True(audit.Contains("login failed") && audit.Contains("login ok (Token)") && audit.Contains("CSRF") && audit.Contains("another site") && audit.Contains("logout"), "audit log: " + audit);
            Assert.False(audit.Contains(s.Token), "the token never appears in the audit log");
        }
        finally
        {
            Volatile.Write(ref stop, true);
            server.Stop();
        }
        try
        {
            using var c = new TcpClient("127.0.0.1", port);
            throw new AssertException("port still open after Stop");
        }
        catch (SocketException)
        {
            // closed
        }
    }
}
