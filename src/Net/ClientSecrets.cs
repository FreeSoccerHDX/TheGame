using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Gnomeworks.Net;

// 0.43 secrets of the player, kept apart from settings.json in "<settings>.secrets.json" (user://settings.secrets.json):
//  * keys: the secret key per server (PlayerIdentities) - proves on every join that this is the same player;
//  * passwords: join passwords kept with "Passwort speichern" (0.42).
// On Windows every value is encrypted for the Windows user with DPAPI (CryptProtectData, CurrentUser scope) - called
// directly from crypt32.dll, so the game needs no extra package (System.Security.Cryptography.ProtectedData) in its
// exports. Elsewhere there is no such store: the values stay readable, but the file gets the rights 600 (only this user)
// and says so in "hinweis". Godot-free (CoreTests).

public sealed partial class ClientSecrets
{
    public const string Suffix = ".secrets.json";
    const string DpapiPrefix = "dpapi:", PlainPrefix = "plain:";
    public const string PlainNote = "Nicht verschlüsselt (kein Windows): die Datei ist nur für deinen Benutzer lesbar (Rechte 600). Nicht weitergeben.";
    public const string DpapiNote = "Mit deinem Windows-Benutzer verschlüsselt (DPAPI). Nicht weitergeben.";

    public string Hinweis { get; set; } = "";
    /// <summary>Server key ("host:port", JoinPassword.Key) → protected secret key.</summary>
    public Dictionary<string, string> Keys { get; set; } = new();
    /// <summary>Server key → protected join password.</summary>
    public Dictionary<string, string> Passwords { get; set; } = new();
    /// <summary>0.49: what this player has on a server, by the server's fixed id (ClientServers49.cs).</summary>
    public Dictionary<string, KnownServer> Servers { get; set; } = new();
    /// <summary>0.49: address ("host:port") → id of the server met there last.</summary>
    public Dictionary<string, string> Addresses { get; set; } = new();

    [JsonIgnore] public string FilePath { get; private set; }

    /// <summary>Tests: false = store as on systems without DPAPI.</summary>
    [JsonIgnore] public bool UseDpapi { get; set; } = OperatingSystem.IsWindows();

    static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase, PropertyNameCaseInsensitive = true };

    /// <summary>The secrets file belonging to a settings file (settings.json → settings.secrets.json).</summary>
    public static string PathFor(string settingsPath)
    {
        string full = Path.GetFullPath(settingsPath);
        return Path.Combine(Path.GetDirectoryName(full) ?? ".", Path.GetFileNameWithoutExtension(full) + Suffix);
    }

    /// <summary>Reads the file (missing or unreadable = empty; a value that cannot be decrypted counts as missing).</summary>
    public static ClientSecrets Load(string path)
    {
        ClientSecrets s = null;
        try
        {
            if (!string.IsNullOrEmpty(path) && File.Exists(path)) s = JsonSerializer.Deserialize<ClientSecrets>(File.ReadAllText(path), Json);
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException or NotSupportedException) { }
        s ??= new ClientSecrets();
        s.Keys = Clean(s.Keys);
        s.Passwords = Clean(s.Passwords);
        s.Addresses = Clean(s.Addresses);
        s.Servers = (s.Servers ?? new()).Where(kv => !string.IsNullOrEmpty(kv.Key) && kv.Value != null).Take(200).ToDictionary(kv => kv.Key, kv => kv.Value);
        s.FilePath = string.IsNullOrEmpty(path) ? null : Path.GetFullPath(path);
        return s;
    }

    static Dictionary<string, string> Clean(Dictionary<string, string> d) =>
        (d ?? new()).Where(kv => !string.IsNullOrWhiteSpace(kv.Key) && !string.IsNullOrEmpty(kv.Value))
            .GroupBy(kv => kv.Key.Trim().ToLowerInvariant()).Take(200).ToDictionary(g => g.Key, g => g.Last().Value);

    /// <summary>The key of a server; a new random one is made (and saved) on the first join there.</summary>
    public string KeyFor(string host, int port)
    {
        string server = JoinPassword.Key(host, port);
        if (Keys.TryGetValue(server, out var stored) && Unprotect(stored) is { } key && PlayerIdentities.IsValidKey(key)) return key;
        key = PlayerIdentities.NewKey();
        Keys[server] = Protect(key);
        Save();
        return key;
    }

    /// <summary>The kept password of a server, null = none.</summary>
    public string PasswordFor(string host, int port) =>
        Passwords.TryGetValue(JoinPassword.Key(host, port), out var stored) && Unprotect(stored) is { Length: > 0 } pw ? pw : null;

    /// <summary>Keeps (or with null forgets) the password of a server; saved at once (null = done, else the problem).</summary>
    public string RememberPassword(string host, int port, string password)
    {
        string server = JoinPassword.Key(host, port);
        if (string.IsNullOrEmpty(password)) Passwords.Remove(server);
        else Passwords[server] = Protect(password);
        return Save();
    }

    public string Protect(string value)
    {
        if (UseDpapi && OperatingSystem.IsWindows() && Dpapi.Protect(Encoding.UTF8.GetBytes(value)) is { } enc) return DpapiPrefix + Convert.ToBase64String(enc);
        return PlainPrefix + value;
    }

    public static string Unprotect(string stored)
    {
        if (string.IsNullOrEmpty(stored)) return null;
        if (stored.StartsWith(PlainPrefix, StringComparison.Ordinal)) return stored[PlainPrefix.Length..];
        if (!stored.StartsWith(DpapiPrefix, StringComparison.Ordinal) || !OperatingSystem.IsWindows()) return null;
        try
        {
            return Dpapi.Unprotect(Convert.FromBase64String(stored[DpapiPrefix.Length..])) is { } plain ? Encoding.UTF8.GetString(plain) : null;
        }
        catch (FormatException)
        {
            return null;
        }
    }

    /// <summary>Writes the file atomically (rights 600 outside Windows); null = done, else the problem.</summary>
    public string Save()
    {
        if (FilePath == null) return null;
        bool plain = Keys.Values.Concat(Passwords.Values).Any(v => v.StartsWith(PlainPrefix, StringComparison.Ordinal));
        Hinweis = plain ? PlainNote : DpapiNote;
        try
        {
            string dir = Path.GetDirectoryName(FilePath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            string tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(this, Json), new UTF8Encoding(false));
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(tmp, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            Gnomeworks.Game.SaveWriter.Commit(tmp, FilePath); // retries while something else reads the old file
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return $"{Path.GetFileName(FilePath)} not written: {e.Message}";
        }
    }

    /// <summary>Windows DPAPI (crypt32.dll), CurrentUser scope, no UI.</summary>
    static class Dpapi
    {
        [StructLayout(LayoutKind.Sequential)]
        struct DataBlob
        {
            public int Size;
            public IntPtr Data;
        }

        const int UiForbidden = 0x1;

        [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern bool CryptProtectData(ref DataBlob dataIn, string description, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, ref DataBlob dataOut);

        [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern bool CryptUnprotectData(ref DataBlob dataIn, IntPtr description, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, ref DataBlob dataOut);

        [DllImport("kernel32.dll")]
        static extern IntPtr LocalFree(IntPtr mem);

        public static byte[] Protect(byte[] data) => Run(data, true);
        public static byte[] Unprotect(byte[] data) => Run(data, false);

        static byte[] Run(byte[] data, bool protect)
        {
            var input = new DataBlob { Size = data.Length, Data = Marshal.AllocHGlobal(Math.Max(1, data.Length)) };
            var output = new DataBlob();
            try
            {
                Marshal.Copy(data, 0, input.Data, data.Length);
                bool ok = protect
                    ? CryptProtectData(ref input, "Gnomeworks", IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, UiForbidden, ref output)
                    : CryptUnprotectData(ref input, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, UiForbidden, ref output);
                if (!ok || output.Data == IntPtr.Zero) return null;
                var result = new byte[output.Size];
                Marshal.Copy(output.Data, result, 0, output.Size);
                return result;
            }
            catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
            {
                return null;
            }
            finally
            {
                Marshal.FreeHGlobal(input.Data);
                if (output.Data != IntPtr.Zero) LocalFree(output.Data);
            }
        }
    }
}
