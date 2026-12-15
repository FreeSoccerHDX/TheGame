using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace Gnomeworks.Net;

// 0.42: web administration of the dedicated server ("Web-Verwaltung", docs/SERVER.md). Godot-free (compiled into
// tools/CoreTests): settings in server.json, secrets, sessions, CSRF tokens and the login rate limit. The HTTP part
// is WebAdminHttp.cs, the page WebAdminPage.cs, the game side src/Main/MainWebAdmin.cs.

/// <summary>"webAdmin" in server.json.</summary>
public sealed class WebAdminSettings
{
    public const int DefaultPort = 7780;
    public const string DefaultBind = "127.0.0.1";

    /// <summary>false = no web administration at all.</summary>
    public bool Enabled { get; set; } = true;
    /// <summary>TCP port of the panel (0 = off; --admin-port wins).</summary>
    public int Port { get; set; } = DefaultPort;
    /// <summary>Address to listen on. Default loopback only; "0.0.0.0" = all interfaces (then only behind SSH tunnel or an HTTPS proxy).</summary>
    public string Bind { get; set; } = DefaultBind;
    /// <summary>Random admin token, made at the first start and printed once on the console.</summary>
    public string Token { get; set; } = "";
    /// <summary>A password typed into server.json by hand: hashed into <see cref="PasswordHash"/> at the next start and removed.</summary>
    public string Password { get; set; }
    /// <summary>PBKDF2 hash of the optional admin password (login with the token or this password).</summary>
    public string PasswordHash { get; set; } = "";
    /// <summary>A session ends after this many minutes without a request.</summary>
    public double SessionMinutes { get; set; } = 60;

    public void Normalize()
    {
        Port = Math.Clamp(Port, 0, 65535);
        Bind = string.IsNullOrWhiteSpace(Bind) ? DefaultBind : Bind.Trim();
        Token = (Token ?? "").Trim();
        PasswordHash = (PasswordHash ?? "").Trim();
        SessionMinutes = double.IsFinite(SessionMinutes) ? Math.Clamp(SessionMinutes, 5, 24 * 60) : 60;
    }

    /// <summary>
    /// Makes a token when there is none and hashes a plain <see cref="Password"/>. True = changed (save server.json);
    /// <paramref name="newToken"/> = a token was made (print it once).
    /// </summary>
    public bool EnsureSecrets(out bool newToken)
    {
        newToken = false;
        bool changed = false;
        if (Token.Length < 16)
        {
            Token = WebSecrets.NewToken();
            newToken = changed = true;
        }
        if (Password != null)
        {
            PasswordHash = Password.Length > 0 ? WebSecrets.HashPassword(Password) : "";
            Password = null;
            changed = true;
        }
        return changed;
    }
}

/// <summary>Random values, password hashes and comparisons in constant time.</summary>
public static class WebSecrets
{
    public const int Iterations = 100_000;

    /// <summary>128 random bits as 32 lowercase hex characters (easy to copy from a console).</summary>
    public static string NewToken() => Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();

    /// <summary>256 random bits, URL-safe base64 without padding (session ids, CSRF tokens).</summary>
    public static string NewId() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>"pbkdf2-sha256$ITERATIONS$SALT$HASH" (base64).</summary>
    public static string HashPassword(string password, int iterations = Iterations)
    {
        byte[] salt = RandomNumberGenerator.GetBytes(16);
        byte[] hash = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password ?? ""), salt, iterations, HashAlgorithmName.SHA256, 32);
        return $"pbkdf2-sha256${iterations}${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}";
    }

    public static bool VerifyPassword(string password, string stored)
    {
        if (string.IsNullOrEmpty(password) || string.IsNullOrEmpty(stored)) return false;
        var p = stored.Split('$');
        if (p.Length != 4 || p[0] != "pbkdf2-sha256" || !int.TryParse(p[1], out int iterations) || iterations < 1000 || iterations > 10_000_000) return false;
        try
        {
            byte[] salt = Convert.FromBase64String(p[2]), want = Convert.FromBase64String(p[3]);
            byte[] got = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), salt, iterations, HashAlgorithmName.SHA256, want.Length);
            return CryptographicOperations.FixedTimeEquals(got, want);
        }
        catch (FormatException)
        {
            return false;
        }
    }

    /// <summary>Equal and not empty; the time does not depend on where the texts differ.</summary>
    public static bool Same(string a, string b)
    {
        if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return false;
        return CryptographicOperations.FixedTimeEquals(SHA256.HashData(Encoding.UTF8.GetBytes(a)), SHA256.HashData(Encoding.UTF8.GetBytes(b)));
    }
}

/// <summary>A logged-in browser.</summary>
public sealed class WebSession
{
    public string Id { get; init; }
    /// <summary>Sent back by the page in the X-CSRF-Token header of every POST.</summary>
    public string Csrf { get; init; }
    public string Ip { get; init; }
    /// <summary>"Token" or "Passwort".</summary>
    public string Via { get; init; }
    public DateTime CreatedUtc { get; init; }
    public DateTime LastUsedUtc { get; set; }
}

public enum LoginOutcome { Ok, Wrong, Locked }

public sealed record LoginResult(LoginOutcome Outcome, WebSession Session, int RetryAfterSeconds);

/// <summary>Login, sessions, CSRF and the rate limit of failed logins (thread-safe).</summary>
public sealed class WebAdminAuth
{
    public const string CookieName = "gw_admin";
    /// <summary>Failed logins of one address within <see cref="FailureWindow"/> before it is locked.</summary>
    public const int MaxFailures = 5;
    public static readonly TimeSpan FailureWindow = TimeSpan.FromMinutes(10);
    /// <summary>First lock; every further lock of the same address doubles it up to <see cref="LockMax"/>.</summary>
    public static readonly TimeSpan LockBase = TimeSpan.FromMinutes(1);
    public static readonly TimeSpan LockMax = TimeSpan.FromMinutes(30);
    /// <summary>A session ends at the latest this long after the login.</summary>
    public static readonly TimeSpan SessionMax = TimeSpan.FromHours(12);
    public const int MaxSessions = 16;

    sealed class Failures
    {
        public int Count, Locks;
        public DateTime First, LockedUntil;
    }

    readonly WebAdminSettings _settings;
    readonly object _lock = new();
    readonly Dictionary<string, WebSession> _sessions = new(StringComparer.Ordinal);
    readonly Dictionary<string, Failures> _failures = new(StringComparer.Ordinal);

    public WebAdminAuth(WebAdminSettings settings) => _settings = settings ?? new WebAdminSettings();

    public int SessionCount
    {
        get { lock (_lock) return _sessions.Count; }
    }

    /// <summary>
    /// Checks the token or the password. A locked address is refused before the secret is looked at; the 5th failure
    /// within 10 minutes locks it (1 min, then 2, 4, … up to 30 min).
    /// </summary>
    public LoginResult Login(string ip, string secret, DateTime now)
    {
        ip ??= "";
        lock (_lock)
        {
            if (_failures.TryGetValue(ip, out var f) && f.LockedUntil > now)
                return new LoginResult(LoginOutcome.Locked, null, (int)Math.Ceiling((f.LockedUntil - now).TotalSeconds));
            string via = WebSecrets.Same(secret, _settings.Token) ? "Token"
                : WebSecrets.VerifyPassword(secret, _settings.PasswordHash) ? "Passwort" : null;
            if (via == null)
            {
                if (f == null || now - f.First > FailureWindow)
                {
                    int locks = f?.Locks ?? 0;
                    f = _failures[ip] = new Failures { First = now, Locks = locks };
                }
                f.Count++;
                if (f.Count >= MaxFailures)
                {
                    var lockFor = TimeSpan.FromTicks(Math.Min(LockMax.Ticks, LockBase.Ticks << Math.Min(f.Locks, 10)));
                    f.LockedUntil = now + lockFor;
                    f.Locks++;
                    f.Count = 0;
                    f.First = now;
                    return new LoginResult(LoginOutcome.Locked, null, (int)Math.Ceiling(lockFor.TotalSeconds));
                }
                return new LoginResult(LoginOutcome.Wrong, null, 0);
            }
            _failures.Remove(ip);
            Prune(now);
            while (_sessions.Count >= MaxSessions)
                _sessions.Remove(_sessions.Values.OrderBy(s => s.LastUsedUtc).First().Id);
            var session = new WebSession { Id = WebSecrets.NewId(), Csrf = WebSecrets.NewId(), Ip = ip, Via = via, CreatedUtc = now, LastUsedUtc = now };
            _sessions[session.Id] = session;
            return new LoginResult(LoginOutcome.Ok, session, 0);
        }
    }

    /// <summary>The session of the cookie header, or null (unknown, idle too long, older than 12 h). Refreshes its idle time.</summary>
    public WebSession Validate(string cookieHeader, DateTime now)
    {
        string id = CookieValue(cookieHeader, CookieName);
        if (string.IsNullOrEmpty(id)) return null;
        lock (_lock)
        {
            if (!_sessions.TryGetValue(id, out var s)) return null;
            if (Expired(s, now))
            {
                _sessions.Remove(id);
                return null;
            }
            s.LastUsedUtc = now;
            return s;
        }
    }

    bool Expired(WebSession s, DateTime now) =>
        now - s.LastUsedUtc > TimeSpan.FromMinutes(_settings.SessionMinutes) || now - s.CreatedUtc > SessionMax;

    void Prune(DateTime now)
    {
        foreach (var id in _sessions.Values.Where(s => Expired(s, now)).Select(s => s.Id).ToList()) _sessions.Remove(id);
        foreach (var ip in _failures.Where(kv => kv.Value.LockedUntil <= now && now - kv.Value.First > FailureWindow && kv.Value.Locks == 0).Select(kv => kv.Key).ToList())
            _failures.Remove(ip);
    }

    /// <summary>The X-CSRF-Token header matches the session's token.</summary>
    public static bool CheckCsrf(WebSession session, string header) => session != null && WebSecrets.Same(header, session.Csrf);

    public void Logout(string id)
    {
        lock (_lock) _sessions.Remove(id ?? "");
    }

    /// <summary>Ends every session except <paramref name="keepId"/> (a new token, a new password).</summary>
    public int LogoutAll(string keepId = null)
    {
        lock (_lock)
        {
            var drop = _sessions.Keys.Where(k => k != keepId).ToList();
            foreach (var k in drop) _sessions.Remove(k);
            return drop.Count;
        }
    }

    /// <summary>The session cookie: never readable by scripts, never sent by other sites.</summary>
    public string SetCookie(WebSession s, bool secure) =>
        $"{CookieName}={s.Id}; Path=/; HttpOnly; SameSite=Strict; Max-Age={(int)SessionMax.TotalSeconds}{(secure ? "; Secure" : "")}";

    public static string ClearCookie() => $"{CookieName}=; Path=/; HttpOnly; SameSite=Strict; Max-Age=0";

    /// <summary>Value of one cookie in a Cookie header ("a=1; gw_admin=xyz").</summary>
    public static string CookieValue(string cookieHeader, string name)
    {
        if (string.IsNullOrEmpty(cookieHeader)) return null;
        foreach (var part in cookieHeader.Split(';'))
        {
            int eq = part.IndexOf('=');
            if (eq <= 0) continue;
            if (part[..eq].Trim() == name) return part[(eq + 1)..].Trim();
        }
        return null;
    }
}
