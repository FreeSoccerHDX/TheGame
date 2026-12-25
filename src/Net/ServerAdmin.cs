using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Gnomeworks.Net;

// 0.19 (roadmap stage 48): server configuration, roles, bans and the admin command parser.
// Godot-free (compiled into tools/CoreTests). The authority runs the commands (ChatDesk.cs);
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
    public string Name { get; set; } = "Gnomeworks Server";
    /// <summary>World loaded (or created) by a dedicated server.</summary>
    public string World { get; set; } = "Server";
    /// <summary>Map type of a world the server creates (a key of MapTypes: continent, inland_sea, big_islands, …); an existing world keeps its own.</summary>
    public string MapType { get; set; } = "continent";
    /// <summary>New worlds of the types two_continents and four_continents: the continents are joined by land bridges.</summary>
    public bool LandBridges { get; set; } = true;
    /// <summary>0.47.1: difficulty of the AI villages: "easy", "normal", "hard", or "world" = the world's own option ("Neue Welt").</summary>
    public string AiVillages { get; set; } = Gnomeworks.Game.AiVillageRules.KeyWorld;
    public int Port { get; set; } = NetConst.DefaultPort;
    /// <summary>Local address to listen on; "" = all interfaces.</summary>
    public string Bind { get; set; } = "";
    public int MaxPlayers { get; set; } = NetConst.MaxPlayers;
    /// <summary>Join password; "" = none.</summary>
    public string Password { get; set; } = "";
    /// <summary>0.49: who may join: "open", "ask" (somebody with /allow lets new players in) or "list" (only <see cref="Allowed"/>); ServerAccess.</summary>
    public string Access { get; set; } = ServerAccess.Open;
    /// <summary>0.49: PlayerIds that were let in ("ask", "list"); /allow and /deny change it.</summary>
    public List<string> Allowed { get; set; } = new();
    /// <summary>
    /// 0.49: what new players are in the shared village: "guests" help but do not manage, "members" may do everything. ""
    /// = a host's world takes guests; on a dedicated server everybody without a clan is equal (HomeClan49.cs).
    /// </summary>
    public string NewPlayers { get; set; } = "";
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
    /// <summary>0.31: permission groups (default, moderator, admin, own ones) and per-player groups and nodes (Permissions.cs).</summary>
    public PermissionConfig Permissions { get; set; } = new();
    /// <summary>0.42: the web administration (WebAdminAuth.cs, docs/SERVER.md "Web-Verwaltung").</summary>
    public WebAdminSettings WebAdmin { get; set; } = new();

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
        Allowed = (Allowed ?? new()).Where(NetRules.IsValidPlayerId).Distinct(StringComparer.OrdinalIgnoreCase).ToList(); // 0.49
        Access = ServerAccess.Clean(Access);
        NewPlayers = (NewPlayers ?? "").Trim().ToLowerInvariant() is "guests" or "members" ? NewPlayers.Trim().ToLowerInvariant() : "";
        MaxPlayers = Math.Clamp(MaxPlayers, 1, 64);
        BackupsKept = Math.Clamp(BackupsKept, 1, 1000);
        BackupMinutes = double.IsFinite(BackupMinutes) ? Math.Max(0, BackupMinutes) : 0;
        StatusLogSeconds = double.IsFinite(StatusLogSeconds) ? Math.Max(0, StatusLogSeconds) : 0;
        Name ??= "";
        World ??= "Server";
        MapType = Gnomeworks.Game.MapTypes.TryParse(MapType, out var map) ? Gnomeworks.Game.MapTypes.Key(map) : MapType.Trim(); // unknown: reported when a world is created
        AiVillages = Gnomeworks.Game.AiVillageRules.NormalKey(AiVillages);
        Bind ??= "";
        Password ??= "";
        Motd ??= "";
        Permissions ??= new PermissionConfig();
        Permissions.Normalize();
        WebAdmin ??= new WebAdminSettings();
        WebAdmin.Normalize();
    }

    /// <summary>Writes the file atomically (temp file, then replace).</summary>
    public void Save(string path) => WriteAtomic(path, JsonSerializer.Serialize(this, Json));

    internal static void WriteAtomic(string path, string text)
    {
        string dir = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        string tmp = path + ".tmp";
        File.WriteAllText(tmp, text, new UTF8Encoding(false));
        Gnomeworks.Game.SaveWriter.Commit(tmp, path); // retries while something else reads the old file
    }

    internal static string StripBom(string text) => text.Length > 0 && text[0] == '﻿' ? text[1..] : text;
}

/// <summary>One ban (bans.json next to server.json).</summary>
public sealed record BanEntry(string PlayerId, string Name, string Reason, string By, DateTime Utc);

/// <summary>0.49: an address nobody may join from until <paramref name="UntilUtc"/> ("/ban" with "--ip"; addresses change hands, so it always ends).</summary>
public sealed record AddressBan(string Ip, string PlayerId, string Name, DateTime UntilUtc);

/// <summary>Persistent bans by PlayerId.</summary>
public sealed class BanList
{
    public List<BanEntry> Entries { get; set; } = new();
    /// <summary>0.49: temporary bans of addresses, beside the ban of the player.</summary>
    public List<AddressBan> Addresses { get; set; } = new();
    /// <summary>Hours an address stays banned.</summary>
    public const double AddressHours = 24;

    public AddressBan FindAddress(string ip, DateTime utc) =>
        string.IsNullOrEmpty(ip) ? null : Addresses.FirstOrDefault(a => a.UntilUtc > utc && string.Equals(a.Ip, ip, StringComparison.OrdinalIgnoreCase));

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

    public bool Remove(string playerId) => Addresses.RemoveAll(a => string.Equals(a.PlayerId, playerId, StringComparison.OrdinalIgnoreCase)) + Entries.RemoveAll(b => string.Equals(b.PlayerId, playerId, StringComparison.OrdinalIgnoreCase)) > 0;

    public static BanList Load(string path, out string error)
    {
        error = null;
        try
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return new BanList();
            var list = JsonSerializer.Deserialize<BanList>(ServerConfig.StripBom(File.ReadAllText(path)), Json) ?? new BanList();
            list.Entries = (list.Entries ?? new()).Where(b => b != null && NetRules.IsValidPlayerId(b.PlayerId)).ToList();
            list.Addresses = (list.Addresses ?? new()).Where(a => a != null && !string.IsNullOrWhiteSpace(a.Ip) && a.UntilUtc > DateTime.UtcNow).ToList(); // 0.49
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
        // 0.43: key hashes of the players (PlayerIdentities.cs), beside server.json; only in memory without one.
        Identities = PlayerIdentities.Load(string.IsNullOrEmpty(configPath) ? null
            : Path.Combine(Path.GetDirectoryName(Path.GetFullPath(configPath)) ?? ".", PlayerIdentities.FileName), out string idError);
        if (idError != null) Errors.Add(idError);
    }

    /// <summary>0.43: which key owns which PlayerId (identities.json); the server binds every accepted join here.</summary>
    public PlayerIdentities Identities { get; }

    /// <summary>
    /// 0.43: the PlayerId meant by a console or web command for a player who is not connected: the name of an earlier
    /// join (identities.json), else the text itself when it is a player id: one known here or of the form every game
    /// makes (32 hex digits). null = neither, so a mistyped name is nobody.
    /// </summary>
    public string OfflineId(string spec)
    {
        spec = (spec ?? "").Trim();
        return Identities.FindByName(spec) ?? (IsPlayerId(spec) ? spec : null);
    }

    bool IsPlayerId(string id) => NetRules.IsValidPlayerId(id)
        && (Guid.TryParseExact(id, "N", out _) || Identities.Players.ContainsKey(id) || IsAdminId(id) || Config.Permissions.Players.ContainsKey(id));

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
        bool listed = Config.Admins.RemoveAll(a => string.Equals(a, playerId, StringComparison.OrdinalIgnoreCase)) > 0;
        bool grouped = Config.Permissions.Players.TryGetValue(playerId ?? "", out var p)
                       && p.Groups.RemoveAll(g => string.Equals(g, PermissionNodes.AdminGroup, StringComparison.OrdinalIgnoreCase)) > 0;
        if (!listed && !grouped) return false;
        SaveConfig();
        return true;
    }

    // ---------------------------------------------------------------- 0.31 permissions

    /// <summary>True when the player is in the admin group ("admins" list or permissions → players → groups).</summary>
    public bool InAdminGroup(string playerId) => Resolve(playerId).Groups.Contains(PermissionNodes.AdminGroup, StringComparer.OrdinalIgnoreCase);

    /// <summary>The effective permissions of a player (own nodes, groups with inheritance, default).</summary>
    public PermissionSet Resolve(string playerId) => Config.Permissions.Resolve(playerId, IsAdminId(playerId));

    /// <summary>
    /// /grant: a node ("game.command.time", "-game.command.op", "mymod.*") or a group ("@moderator") for a player.
    /// Returns null when done, else the German problem.
    /// </summary>
    public string Grant(string playerId, string name, string what)
    {
        if (!NetRules.IsValidPlayerId(playerId)) return "Ungültige Spieler-Id.";
        var p = Config.Permissions.Player(playerId);
        if (!string.IsNullOrWhiteSpace(name)) p.Name = name;
        if (what != null && what.StartsWith("@"))
        {
            string g = PermissionNodes.Clean(what[1..]);
            if (g == null || !Config.Permissions.Groups.ContainsKey(g)) return $"Gruppe „{what[1..]}“ gibt es nicht (/groups).";
            if (g == PermissionNodes.DefaultGroup) return "In der Gruppe „default“ ist jeder schon.";
            if (p.Groups.Contains(g, StringComparer.OrdinalIgnoreCase)) return $"Schon in der Gruppe „{g}“.";
            p.Groups.Add(g);
        }
        else
        {
            string node = PermissionNodes.Clean(what);
            if (node == null || !PermissionNodes.IsValid(node)) return $"Ungültiges Recht „{what}“ (z. B. game.command.time, game.command.*, -game.command.op).";
            string opposite = node.StartsWith("-") ? node[1..] : "-" + node;
            p.Permissions.RemoveAll(x => x == opposite);
            if (p.Permissions.Contains(node)) return $"Das Recht „{node}“ ist schon eingetragen.";
            p.Permissions.Add(node);
        }
        SaveConfig();
        return null;
    }

    /// <summary>/revoke: removes a node or a group ("@moderator"; "@admin" also clears the admin list). Null = done.</summary>
    public string Revoke(string playerId, string what)
    {
        Config.Permissions.Players.TryGetValue(playerId ?? "", out var p);
        bool removed;
        if (what != null && what.StartsWith("@"))
        {
            string g = PermissionNodes.Clean(what[1..]);
            removed = p != null && p.Groups.RemoveAll(x => x == g) > 0;
            if (g == PermissionNodes.AdminGroup)
                removed |= Config.Admins.RemoveAll(a => string.Equals(a, playerId, StringComparison.OrdinalIgnoreCase)) > 0;
            if (!removed) return $"Nicht in der Gruppe „{g}“.";
        }
        else
        {
            string node = PermissionNodes.Clean(what);
            removed = p != null && p.Permissions.Remove(node ?? "");
            if (!removed) return $"Das Recht „{what}“ ist nicht eigens eingetragen (Gruppenrechte ändert man in server.json).";
        }
        if (p != null && p.Groups.Count == 0 && p.Permissions.Count == 0) Config.Permissions.Players.Remove(playerId);
        SaveConfig();
        return null;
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

    /// <summary>0.49: nobody joins from this address for <see cref="BanList.AddressHours"/> (never this machine itself).</summary>
    public bool BanAddress(string ip, BanEntry ban)
    {
        if (string.IsNullOrWhiteSpace(ip) || ConnectionGuard.IsLoopback(ip)) return false;
        Bans.Addresses.RemoveAll(a => string.Equals(a.Ip, ip, StringComparison.OrdinalIgnoreCase));
        Bans.Addresses.Add(new AddressBan(ip, ban.PlayerId, ban.Name, ban.Utc.AddHours(BanList.AddressHours)));
        SaveBans();
        return true;
    }

    /// <summary>0.49: join check of the address.</summary>
    public string AddressBanText(string ip, DateTime utc) => Bans.FindAddress(ip, utc) == null ? null : AdminText.AddressBanned;

    /// <summary>0.49: changes server.json (the host's dialog, /allow, /deny) and writes it.</summary>
    public void Change(Action<ServerConfig> change)
    {
        change(Config);
        Config.Normalize();
        SaveConfig();
    }

    /// <summary>0.49: was this player let in before?</summary>
    public bool IsAllowed(string playerId) =>
        !string.IsNullOrEmpty(playerId) && (Config.Allowed.Contains(playerId, StringComparer.OrdinalIgnoreCase) || IsAdminId(playerId));

    /// <summary>Join check: German refusal text for a banned player, else null.</summary>
    public string BanText(string playerId) => Bans.Find(playerId) is { } b ? AdminText.Banned(b.Reason) : null;

    /// <summary>0.42: join check of the password ("" = none needed); a missing or wrong one is asked for (JoinPassword.cs).</summary>
    public JoinPassword.Verdict CheckPassword(string given, int wrongBefore, out bool wrong) =>
        JoinPassword.Check(Config.Password, given, wrongBefore, out wrong);

    public void SaveConfig()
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
    public static string NoRights(string command) => $"Dazu fehlen dir die Rechte: „/{command}“ darfst du nicht benutzen.";
    public static string Kicked(string reason) => string.IsNullOrWhiteSpace(reason) ? "Du wurdest vom Server geworfen." : $"Du wurdest vom Server geworfen. Grund: {reason}";
    public static string BannedNow(string reason) => string.IsNullOrWhiteSpace(reason) ? "Du wurdest auf diesem Server gesperrt." : $"Du wurdest auf diesem Server gesperrt. Grund: {reason}";
    public static string Banned(string reason) => string.IsNullOrWhiteSpace(reason) ? "Du bist auf diesem Server gesperrt." : $"Du bist auf diesem Server gesperrt. Grund: {reason}";
    public const string AddressBanned = "Von dieser Adresse darf im Moment niemand beitreten.";
    public const string Unknown = "Unbekannter Befehl. „/help“ zeigt alle Befehle.";
}

/// <summary>Parsing of chat commands ("/kick Udo zu laut") and who may use them.</summary>
public static class AdminCommands
{
    public const int MaxChatLength = 200;

    /// <summary>
    /// 0.31: the game's own commands for the registry (ChatDesk.Commands.cs). Permission "game.command.&lt;name&gt;"
    /// unless set; the default groups (PermissionConfig.DefaultGroups) decide who may use them.
    /// </summary>
    public static List<CommandSpec> BuiltIns()
    {
        static CommandSpec C(string name, string usage, string desc, string[] aliases = null, CommandArg[] args = null, string perm = null, string details = "") => new()
        {
            Name = name, Usage = usage, Description = desc, Aliases = aliases ?? Array.Empty<string>(), Args = args ?? Array.Empty<CommandArg>(),
            Permission = perm ?? PermissionNodes.Command(name), Details = details,
        };
        var player = new CommandArg("player", Completers.Player);
        var reason = new CommandArg("reason", Optional: true, Rest: true);
        return new List<CommandSpec>
        {
            C("help", "/help [page|command]", "Befehle seitenweise oder einen Befehl genau erklären", new[] { "?" },
                new[] { new CommandArg("page|command", Completers.Command, true) }),
            C("players", "/players", "Wer ist verbunden (mit Gruppe)", new[] { "list" }),
            C("perms", "/perms [player|@group]", "Eigene Rechte und Gruppen zeigen (andere: Recht game.command.permissions)", null,
                new[] { new CommandArg("player|@group", Completers.Player, true) }),
            C("groups", "/groups", "Rechtegruppen mit Vererbung zeigen", perm: "game.command.permissions"),
            C("grant", "/grant <player> <permission|@group>", "Einem Spieler ein Recht oder eine Gruppe geben (bleibt gespeichert)", null,
                new[] { player, new CommandArg("permission|@group", Completers.Permission) }, "game.command.permissions",
                "Gibt einem Spieler ein Recht (game.command.time, game.command.*, -game.command.op verbietet) oder eine Gruppe (@moderator). Steht danach in server.json."),
            C("revoke", "/revoke <player> <permission|@group>", "Ein eigens gegebenes Recht oder eine Gruppe wieder nehmen", null,
                new[] { player, new CommandArg("permission|@group", Completers.Permission) }, "game.command.permissions"),
            C("kick", "/kick <player> [reason]", "Spieler hinauswerfen", null, new[] { player, reason }),
            C("ban", "/ban <player|player-id> [--ip] [reason]", "Spieler sperren (bleibt gespeichert)", null, new[] { player, reason },
                details: "Sperrt die Spieler-Id. Mit einer neuen Installation bekommt jemand eine neue Id: „--ip“ sperrt zusätzlich seine Adresse für 24 Stunden. Sicher ist nur, wer herein darf, selbst zu bestimmen (Zugang „ask“ oder „list“)."),
            C("allow", "/allow <player|#id>", "Einen wartenden Spieler hereinlassen (bleibt gespeichert)", null, new[] { player }, PermissionNodes.Command("kick")), // 0.49
            C("deny", "/deny <player|#id>", "Einen wartenden Spieler abweisen oder eine Zulassung zurücknehmen", null, new[] { player }, PermissionNodes.Command("kick")),
            C("identity", "/identity <player> [former name|player-id]", "Einem Spieler seinen früheren Helden zurückgeben", null,
                new[] { player, new CommandArg("former name|player-id", Optional: true, Rest: true) }, "game.command.permissions",
                "Für Spieler, die nach einem Umzug oder mit neuem Rechner als Neue ankommen: Der verbundene Spieler bekommt Held, Inventar, Clan und Rechte des früheren. Ohne zweiten Namen: der letzte Spieler, der unter demselben Namen hier war."),
            C("w", "/w <player> <text>", "Einem Spieler etwas flüstern", new[] { "msg" }, new[] { player, new CommandArg("text", Rest: true) }, PermissionNodes.Command("help")),
            C("unban", "/unban <name|player-id>", "Sperre aufheben", null, new[] { new CommandArg("banned", Completers.Banned) }),
            C("save", "/save", "Welt jetzt speichern"),
            C("backup", "/backup", "Sicherung der Welt anlegen"),
            C("restore", "/restore [file|latest]", "Sicherung zurückspielen (nur dedizierter Server, startet neu)", null,
                new[] { new CommandArg("file|latest", Optional: true, Options: new List<string> { "latest" }) }),
            C("time", "/time <HH:MM>", "Uhrzeit setzen", null, new[] { new CommandArg("HH:MM", Completers.Time) }),
            C("weather", "/weather <clear|cloudy|fog|rain|storm|snow|auto>", "Wetter setzen", null,
                new[] { new CommandArg("weather", Completers.Weather) }),
            C("say", "/say <text>", "Servernachricht an alle", null, new[] { new CommandArg("text", Rest: true) }),
            C("op", "/op <player|player-id>", "Adminrechte geben (Gruppe admin)", null, new[] { player }),
            C("deop", "/deop <player|player-id>", "Adminrechte nehmen", null, new[] { player }),
            C("status", "/status", "Zustand des Servers"),
            C("give", "/give <player> <item> [amount]", "Gegenstände ins Dorflager eines Spielers legen", null,
                new[] { player, new CommandArg("item", Completers.Item), new CommandArg("amount", Optional: true, Options: new List<string> { "1", "10", "50", "100" }) }),
        };
    }

    static CommandRegistry _defaults;
    static PermissionSet _defaultPlayer;

    /// <summary>The built-in commands alone (parsing, the compatibility checks below).</summary>
    public static CommandRegistry Defaults
    {
        get
        {
            if (_defaults != null) return _defaults;
            var r = new CommandRegistry();
            foreach (var c in BuiltIns()) r.Register(c);
            return _defaults = r;
        }
    }

    /// <summary>What a player without a group may do (the default group of a fresh server.json).</summary>
    public static PermissionSet DefaultPlayer
    {
        get
        {
            if (_defaultPlayer != null) return _defaultPlayer;
            var cfg = new PermissionConfig();
            cfg.Normalize();
            return _defaultPlayer = cfg.Resolve(null, false);
        }
    }

    /// <summary>Canonical command name of a chat line starting with '/', or null for plain chat (unknown names stay as typed).</summary>
    public static string NameOf(string line)
    {
        var t = Tokenize(line);
        if (t.Count == 0 || !t[0].StartsWith("/") || t[0].Length < 2) return null;
        string n = t[0][1..].ToLowerInvariant();
        return Defaults.Find(n)?.Name ?? n;
    }

    public static bool IsKnown(string name) => name != null && Defaults.Find(name) != null;

    /// <summary>True when a player without a group may not run this built-in command (unknown commands count as admin-only).</summary>
    public static bool NeedsAdmin(string name) => !IsKnown(name) || !DefaultPlayer.Has(Defaults.Find(name).Permission);

    /// <summary>The permission check of the default groups: null = allowed, else the German refusal.</summary>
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
