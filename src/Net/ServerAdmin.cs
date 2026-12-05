using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ModularSandbox.Net;

// 0.19 (roadmap stage 48): server configuration, roles, bans and the admin command parser.
// Godot-free (compiled into tools/CoreTests). The authority runs the commands (GameAuthority.Admin.cs);
// docs/SERVER.md describes the file format and the commands for server admins.

/// <summary>
/// server.json of a dedicated server or a host (concept 14.4 "per Konfigurationsdatei gestartet",
/// chapter 17 group "Multiplayer"). Missing fields keep their defaults; command line switches
/// (--port, --world, …) win over the file.
/// </summary>
public sealed class ServerConfig
{
    public const string FileName = "server.json";
    public const string BansFileName = "bans.json";

    /// <summary>Shown in logs and the status line.</summary>
    public string Name { get; set; } = "Modulare Sandbox Server";
    /// <summary>World loaded (or created) by a dedicated server.</summary>
    public string World { get; set; } = "Server";
    public int Port { get; set; } = NetConst.DefaultPort;
    /// <summary>Local address to listen on; "" = all interfaces.</summary>
    public string Bind { get; set; } = "";
    public int MaxPlayers { get; set; } = NetConst.MaxPlayers;
    /// <summary>Join password; "" = none.</summary>
    public string Password { get; set; } = "";
    /// <summary>PlayerIds (from the players' settings, see /players) with admin rights.</summary>
    public List<string> Admins { get; set; } = new();
    /// <summary>Message of the day, sent to every player on join ("" = none).</summary>
    public string Motd { get; set; } = "";
    /// <summary>Minutes between automatic world backups (0 = off).</summary>
    public double BackupMinutes { get; set; } = 30;
    /// <summary>How many automatic backups are kept (interval and shutdown).</summary>
    public int BackupsKept { get; set; } = 10;
    /// <summary>Concept 5.6: false (default) = the world keeps simulating without players; true = it pauses.</summary>
    public bool PauseWhenEmpty { get; set; }
    /// <summary>Seconds between "[server] status:" log lines (0 = off).</summary>
    public double StatusLogSeconds { get; set; } = 300;
    /// <summary>A world with unreadable files is replaced by its newest healthy backup at start (the broken state is kept as a backup).</summary>
    public bool RestoreCorrupt { get; set; } = true;
    /// <summary>Mods of the world by id (null = keep the world's own selection, mods.json).</summary>
    public List<string> Mods { get; set; }

    static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>Reads the file; a missing file gives the defaults, an unreadable one the defaults and an error text.</summary>
    public static ServerConfig Load(string path, out string error)
    {
        error = null;
        try
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return new ServerConfig();
            var c = JsonSerializer.Deserialize<ServerConfig>(StripBom(File.ReadAllText(path)), Json) ?? new ServerConfig();
            c.Normalize();
            return c;
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException or NotSupportedException)
        {
            error = $"{Path.GetFileName(path)} unreadable ({e.Message.Split('\n')[0]}), using defaults";
            return new ServerConfig();
        }
    }

    public void Normalize()
    {
        Admins = (Admins ?? new()).Where(NetRules.IsValidPlayerId).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        MaxPlayers = Math.Clamp(MaxPlayers, 1, 64);
        BackupsKept = Math.Clamp(BackupsKept, 1, 1000);
        BackupMinutes = double.IsFinite(BackupMinutes) ? Math.Max(0, BackupMinutes) : 0;
        StatusLogSeconds = double.IsFinite(StatusLogSeconds) ? Math.Max(0, StatusLogSeconds) : 0;
        Name ??= "";
        World ??= "Server";
        Bind ??= "";
        Password ??= "";
        Motd ??= "";
    }

    /// <summary>Writes the file atomically (temp file, then replace).</summary>
    public void Save(string path) => WriteAtomic(path, JsonSerializer.Serialize(this, Json));

    internal static void WriteAtomic(string path, string text)
    {
        string dir = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        string tmp = path + ".tmp";
        File.WriteAllText(tmp, text, new UTF8Encoding(false));
        File.Move(tmp, path, overwrite: true);
    }

    internal static string StripBom(string text) => text.Length > 0 && text[0] == '﻿' ? text[1..] : text;
}

/// <summary>One ban (bans.json next to server.json).</summary>
public sealed record BanEntry(string PlayerId, string Name, string Reason, string By, DateTime Utc);

/// <summary>Persistent bans by PlayerId.</summary>
public sealed class BanList
{
    public List<BanEntry> Entries { get; set; } = new();

    static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase, PropertyNameCaseInsensitive = true };

    public BanEntry Find(string playerId) =>
        string.IsNullOrEmpty(playerId) ? null : Entries.FirstOrDefault(b => string.Equals(b.PlayerId, playerId, StringComparison.OrdinalIgnoreCase));

    /// <summary>A ban by PlayerId or (case-insensitive) name.</summary>
    public BanEntry Match(string idOrName) =>
        Find(idOrName) ?? Entries.FirstOrDefault(b => string.Equals(b.Name, idOrName, StringComparison.OrdinalIgnoreCase));

    public void Add(BanEntry ban)
    {
        Entries.RemoveAll(b => string.Equals(b.PlayerId, ban.PlayerId, StringComparison.OrdinalIgnoreCase));
        Entries.Add(ban);
    }

    public bool Remove(string playerId) => Entries.RemoveAll(b => string.Equals(b.PlayerId, playerId, StringComparison.OrdinalIgnoreCase)) > 0;

    public static BanList Load(string path, out string error)
    {
        error = null;
        try
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return new BanList();
            var list = JsonSerializer.Deserialize<BanList>(ServerConfig.StripBom(File.ReadAllText(path)), Json) ?? new BanList();
            list.Entries = (list.Entries ?? new()).Where(b => b != null && NetRules.IsValidPlayerId(b.PlayerId)).ToList();
            return list;
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException or NotSupportedException)
        {
            error = $"{Path.GetFileName(path)} unreadable ({e.Message.Split('\n')[0]}), no bans loaded";
            return new BanList();
        }
    }

    public void Save(string path) => ServerConfig.WriteAtomic(path, JsonSerializer.Serialize(this, Json));
}

/// <summary>
/// Roles and bans of a server (host or dedicated): the config with its admin list, the ban list
/// and where both are stored. Changes by /op, /deop, /ban, /unban are written at once.
/// </summary>
public sealed class ServerAdmin
{
    public ServerConfig Config { get; }
    /// <summary>server.json (null = not stored, tests).</summary>
    public string ConfigPath { get; }
    public BanList Bans { get; }
    public string BansPath { get; }
    /// <summary>Problems while reading or writing the files (logged by the owner).</summary>
    public List<string> Errors { get; } = new();

    public ServerAdmin(ServerConfig config, string configPath = null, BanList bans = null, string bansPath = null)
    {
        Config = config ?? new ServerConfig();
        Config.Normalize();
        ConfigPath = configPath;
        Bans = bans ?? new BanList();
        BansPath = bansPath;
    }

    /// <summary>Reads server.json and bans.json (next to it).</summary>
    public static ServerAdmin Load(string configPath)
    {
        var config = ServerConfig.Load(configPath, out string e1);
        string bansPath = string.IsNullOrEmpty(configPath) ? null : Path.Combine(Path.GetDirectoryName(Path.GetFullPath(configPath)) ?? ".", ServerConfig.BansFileName);
        var bans = BanList.Load(bansPath, out string e2);
        var admin = new ServerAdmin(config, configPath, bans, bansPath);
        if (e1 != null) admin.Errors.Add(e1);
        if (e2 != null) admin.Errors.Add(e2);
        return admin;
    }

    public bool IsAdminId(string playerId) =>
        !string.IsNullOrEmpty(playerId) && Config.Admins.Any(a => string.Equals(a, playerId, StringComparison.OrdinalIgnoreCase));

    public bool Op(string playerId)
    {
        if (!NetRules.IsValidPlayerId(playerId) || IsAdminId(playerId)) return false;
        Config.Admins.Add(playerId);
        SaveConfig();
        return true;
    }

    public bool Deop(string playerId)
    {
        if (Config.Admins.RemoveAll(a => string.Equals(a, playerId, StringComparison.OrdinalIgnoreCase)) == 0) return false;
        SaveConfig();
        return true;
    }

    public void Ban(BanEntry ban)
    {
        Bans.Add(ban);
        SaveBans();
    }

    public bool Unban(string playerId)
    {
        if (!Bans.Remove(playerId)) return false;
        SaveBans();
        return true;
    }

    /// <summary>Join check: German refusal text for a banned player, else null.</summary>
    public string BanText(string playerId) => Bans.Find(playerId) is { } b ? AdminText.Banned(b.Reason) : null;

    /// <summary>Join check of the password ("" = none needed): German refusal text or null.</summary>
    public string PasswordProblem(string given) =>
        string.IsNullOrEmpty(Config.Password) || string.Equals(Config.Password, given ?? "", StringComparison.Ordinal) ? null
        : string.IsNullOrEmpty(given) ? "Dieser Server braucht ein Passwort." : "Falsches Server-Passwort.";

    void SaveConfig()
    {
        if (string.IsNullOrEmpty(ConfigPath)) return;
        try { Config.Save(ConfigPath); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Errors.Add($"{ConfigPath}: {e.Message}"); }
    }

    void SaveBans()
    {
        if (string.IsNullOrEmpty(BansPath)) return;
        try { Bans.Save(BansPath); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Errors.Add($"{BansPath}: {e.Message}"); }
    }
}

/// <summary>German texts of the admin layer (shown to players).</summary>
public static class AdminText
{
    public static string NoRights(string command) => $"Dazu fehlen dir die Rechte: „/{command}“ dürfen nur Admins benutzen.";
    public static string Kicked(string reason) => string.IsNullOrWhiteSpace(reason) ? "Du wurdest vom Server geworfen." : $"Du wurdest vom Server geworfen. Grund: {reason}";
    public static string BannedNow(string reason) => string.IsNullOrWhiteSpace(reason) ? "Du wurdest auf diesem Server gesperrt." : $"Du wurdest auf diesem Server gesperrt. Grund: {reason}";
    public static string Banned(string reason) => string.IsNullOrWhiteSpace(reason) ? "Du bist auf diesem Server gesperrt." : $"Du bist auf diesem Server gesperrt. Grund: {reason}";
    public const string Unknown = "Unbekannter Befehl. „/hilfe“ zeigt alle Befehle.";
}

/// <summary>Parsing of chat commands ("/kick Udo zu laut") and who may use them.</summary>
public static class AdminCommands
{
    public const int MaxChatLength = 200;

    /// <summary>Command → (admin only, German help line). German aliases map to the same commands.</summary>
    public static readonly IReadOnlyDictionary<string, (bool AdminOnly, string Help)> All = new Dictionary<string, (bool, string)>
    {
        ["help"] = (false, "/hilfe – diese Liste"),
        ["players"] = (false, "/players – wer ist verbunden (mit Rolle)"),
        ["kick"] = (true, "/kick <Name|#Id> [Grund] – Spieler hinauswerfen"),
        ["ban"] = (true, "/ban <Name|#Id|Spieler-Id> [Grund] – Spieler sperren (bleibt gespeichert)"),
        ["unban"] = (true, "/unban <Name|Spieler-Id> – Sperre aufheben"),
        ["save"] = (true, "/save – Welt jetzt speichern"),
        ["backup"] = (true, "/backup – Sicherung der Welt anlegen"),
        ["restore"] = (true, "/restore [Datei|neueste] – Sicherung zurückspielen (nur dedizierter Server, startet neu)"),
        ["time"] = (true, "/time <HH:MM> – Uhrzeit setzen"),
        ["weather"] = (true, "/weather <klar|bewölkt|nebel|regen|gewitter|auto> – Wetter setzen"),
        ["say"] = (true, "/say <Text> – Servernachricht an alle"),
        ["op"] = (true, "/op <Name|Spieler-Id> – Adminrechte geben"),
        ["deop"] = (true, "/deop <Name|Spieler-Id> – Adminrechte nehmen"),
        ["status"] = (true, "/status – Zustand des Servers"),
    };

    static readonly Dictionary<string, string> Aliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["hilfe"] = "help", ["?"] = "help", ["spieler"] = "players", ["list"] = "players", ["kicken"] = "kick", ["sperren"] = "ban",
        ["entsperren"] = "unban", ["speichern"] = "save", ["sichern"] = "backup", ["zeit"] = "time", ["wetter"] = "weather",
    };

    /// <summary>Canonical command name of a chat line starting with '/', or null for plain chat.</summary>
    public static string NameOf(string line)
    {
        var t = Tokenize(line);
        if (t.Count == 0 || !t[0].StartsWith("/") || t[0].Length < 2) return null;
        string n = t[0][1..].ToLowerInvariant();
        return Aliases.TryGetValue(n, out var a) ? a : n;
    }

    public static bool IsKnown(string name) => name != null && All.ContainsKey(name);

    /// <summary>True when only admins may run this command (unknown commands count as admin-only).</summary>
    public static bool NeedsAdmin(string name) => !IsKnown(name) || All[name].AdminOnly;

    /// <summary>The permission check: null = allowed, else the German refusal.</summary>
    public static string Check(string name, bool isAdmin) =>
        !IsKnown(name) ? AdminText.Unknown : NeedsAdmin(name) && !isAdmin ? AdminText.NoRights(name) : null;

    /// <summary>Splits a line at spaces; "quoted text" stays one token.</summary>
    public static List<string> Tokenize(string line)
    {
        var list = new List<string>();
        if (string.IsNullOrWhiteSpace(line)) return list;
        var sb = new StringBuilder();
        bool quoted = false, any = false;
        foreach (char c in line.Trim())
        {
            if (c == '"')
            {
                quoted = !quoted;
                any = true;
                continue;
            }
            if (char.IsWhiteSpace(c) && !quoted)
            {
                if (any) list.Add(sb.ToString());
                sb.Clear();
                any = false;
                continue;
            }
            sb.Append(c);
            any = true;
        }
        if (any) list.Add(sb.ToString());
        return list;
    }

    /// <summary>Text after the first <paramref name="skip"/> tokens (the rest of the line, e.g. a reason).</summary>
    public static string Rest(List<string> tokens, int skip) => string.Join(" ", tokens.Skip(skip)).Trim();

    public static string HelpText(bool admin) =>
        "Befehle: " + string.Join(" · ", All.Where(kv => admin || !kv.Value.AdminOnly).Select(kv => kv.Value.Help));

    /// <summary>
    /// Finds a connected player by "#NetId", PlayerId, exact name (case-insensitive) or a unique
    /// name prefix. Returns the player or a German problem text.
    /// </summary>
    public static (PlayerInfo Player, string Problem) FindPlayer(IEnumerable<PlayerInfo> players, string spec)
    {
        var list = (players ?? Enumerable.Empty<PlayerInfo>()).ToList();
        spec = (spec ?? "").Trim();
        if (spec.Length == 0) return (null, "Welcher Spieler? Name oder #Id angeben.");
        if (spec.StartsWith("#") && int.TryParse(spec[1..], out int id))
        {
            var p = list.FirstOrDefault(x => x.NetId == id);
            return p != null ? (p, null) : (null, $"Kein Spieler mit #{id} verbunden.");
        }
        var exact = list.Where(x => string.Equals(x.Name, spec, StringComparison.OrdinalIgnoreCase)
                                    || string.Equals(x.PlayerId, spec, StringComparison.OrdinalIgnoreCase)).ToList();
        if (exact.Count == 1) return (exact[0], null);
        var prefix = list.Where(x => (x.Name ?? "").StartsWith(spec, StringComparison.OrdinalIgnoreCase)).ToList();
        if (exact.Count == 0 && prefix.Count == 1) return (prefix[0], null);
        if (exact.Count > 1 || prefix.Count > 1) return (null, $"„{spec}“ passt auf mehrere Spieler – bitte #Id angeben (/players).");
        return (null, $"Kein Spieler „{spec}“ verbunden.");
    }
}
