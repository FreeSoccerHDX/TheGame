using System;
using System.Collections.Generic;
using System.Linq;

namespace ModularSandbox.Net;

// 0.31 permission system (chat/admin feedback): permission nodes like "game.command.heal", wildcards ("game.command.*",
// "game.*", "*") and denials ("-game.command.op"). Groups in server.json (default, moderator, admin, own ones) inherit
// from each other; players get groups and own nodes. Godot-free (compiled into tools/CoreTests).
//
// Resolution (PermissionSet.Has): the layers are checked in order – the player's own nodes, then each of the player's
// groups (own nodes before inherited ones), "default" last. The first layer with a matching pattern decides; inside a
// layer the most specific pattern wins and a denial wins a tie. No match anywhere = not allowed.

/// <summary>Matching of permission nodes and patterns.</summary>
public static class PermissionNodes
{
    /// <summary>Everything (the owner of a single-player world, the server console, the admin group).</summary>
    public const string All = "*";
    public const string DefaultGroup = "default";
    public const string ModeratorGroup = "moderator";
    public const string AdminGroup = "admin";

    /// <summary>"game.command.kick" for a built-in command name.</summary>
    public static string Command(string name) => "game.command." + (name ?? "").ToLowerInvariant();

    /// <summary>"&lt;modid&gt;.command.&lt;name&gt;" for a command a mod registers.</summary>
    public static string ModCommand(string modId, string name) => $"{Clean(modId)}.command.{(name ?? "").ToLowerInvariant()}";

    /// <summary>Lower case, trimmed; null for empty text.</summary>
    public static string Clean(string node)
    {
        node = (node ?? "").Trim().ToLowerInvariant();
        return node.Length == 0 ? null : node;
    }

    /// <summary>
    /// A valid node or pattern: segments of [a-z0-9_-] separated by dots, optionally ending in ".*", or "*" alone;
    /// a leading "-" (denial) is allowed when <paramref name="allowDeny"/>.
    /// </summary>
    public static bool IsValid(string pattern, bool allowDeny = true)
    {
        pattern = Clean(pattern);
        if (pattern == null) return false;
        if (allowDeny && pattern.StartsWith("-")) pattern = pattern[1..];
        if (pattern == All) return true;
        if (pattern.EndsWith(".*")) pattern = pattern[..^2];
        if (pattern.Length == 0 || pattern.Length > 120) return false;
        foreach (var seg in pattern.Split('.'))
        {
            if (seg.Length == 0) return false;
            foreach (char c in seg)
                if (!(c is >= 'a' and <= 'z' or >= '0' and <= '9' or '_' or '-')) return false;
        }
        return true;
    }

    /// <summary>
    /// Specificity of a pattern that matches <paramref name="node"/>, or -1 if it does not match. "*" = 0,
    /// "game.*" = 2 (one segment, wildcard), "game.command.*" = 4, the exact node = 2 × segments + 1.
    /// </summary>
    public static int Match(string pattern, string node)
    {
        if (pattern == null || node == null) return -1;
        if (pattern == All) return 0;
        if (pattern.EndsWith(".*"))
        {
            string prefix = pattern[..^2];
            if (string.Equals(node, prefix, StringComparison.OrdinalIgnoreCase)
                || node.StartsWith(prefix + ".", StringComparison.OrdinalIgnoreCase))
                return 2 * Segments(prefix);
            return -1;
        }
        return string.Equals(pattern, node, StringComparison.OrdinalIgnoreCase) ? 2 * Segments(node) + 1 : -1;
    }

    static int Segments(string s)
    {
        int n = 1;
        foreach (char c in s)
            if (c == '.') n++;
        return n;
    }
}

/// <summary>A group of server.json ("permissions" → "groups"): nodes and the groups it inherits from.</summary>
public sealed class PermissionGroup
{
    /// <summary>Patterns ("game.command.kick", "game.command.*", "-game.command.op").</summary>
    public List<string> Permissions { get; set; } = new();
    /// <summary>Names of groups whose nodes this group has too (checked after its own).</summary>
    public List<string> Inherits { get; set; } = new();
    /// <summary>German display name (help, /groups); empty = the key.</summary>
    public string Title { get; set; } = "";
}

/// <summary>Groups and nodes of one player (server.json "permissions" → "players" → PlayerId).</summary>
public sealed class PlayerPermissions
{
    public List<string> Groups { get; set; } = new();
    public List<string> Permissions { get; set; } = new();
    /// <summary>Last known name (only for people reading the file).</summary>
    public string Name { get; set; } = "";
}

/// <summary>The "permissions" section of server.json. Missing groups get the defaults.</summary>
public sealed class PermissionConfig
{
    public Dictionary<string, PermissionGroup> Groups { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, PlayerPermissions> Players { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The built-in groups: default (everybody), moderator (kick, time, weather, say), admin (everything).</summary>
    public static Dictionary<string, PermissionGroup> DefaultGroups() => new(StringComparer.OrdinalIgnoreCase)
    {
        [PermissionNodes.DefaultGroup] = new PermissionGroup
        {
            Title = "Spieler",
            Permissions = new() { "game.command.help", "game.command.players", "game.command.perms" },
        },
        [PermissionNodes.ModeratorGroup] = new PermissionGroup
        {
            Title = "Moderator",
            Inherits = new() { PermissionNodes.DefaultGroup },
            Permissions = new() { "game.command.kick", "game.command.time", "game.command.weather", "game.command.say", "game.command.status" },
        },
        [PermissionNodes.AdminGroup] = new PermissionGroup
        {
            Title = "Admin",
            Inherits = new() { PermissionNodes.ModeratorGroup },
            Permissions = new() { PermissionNodes.All },
        },
    };

    /// <summary>Fills in missing built-in groups, drops invalid nodes and empty players; keys lower case.</summary>
    public void Normalize()
    {
        var groups = new Dictionary<string, PermissionGroup>(StringComparer.OrdinalIgnoreCase);
        foreach (var (k, g) in Groups ?? new())
        {
            string key = PermissionNodes.Clean(k);
            if (key == null || g == null) continue;
            g.Permissions = CleanList(g.Permissions, true);
            g.Inherits = (g.Inherits ?? new()).Select(PermissionNodes.Clean).Where(x => x != null && x != key).Distinct().ToList();
            g.Title ??= "";
            groups[key] = g;
        }
        foreach (var (k, g) in DefaultGroups())
            if (!groups.ContainsKey(k)) groups[k] = g;
        Groups = groups;
        var players = new Dictionary<string, PlayerPermissions>(StringComparer.OrdinalIgnoreCase);
        foreach (var (id, p) in Players ?? new())
        {
            if (!NetRules.IsValidPlayerId(id) || p == null) continue;
            p.Groups = (p.Groups ?? new()).Select(PermissionNodes.Clean).Where(x => x != null).Distinct().ToList();
            p.Permissions = CleanList(p.Permissions, true);
            p.Name ??= "";
            if (p.Groups.Count > 0 || p.Permissions.Count > 0) players[id] = p;
        }
        Players = players;
    }

    static List<string> CleanList(List<string> list, bool allowDeny) =>
        (list ?? new()).Select(PermissionNodes.Clean).Where(x => x != null && PermissionNodes.IsValid(x, allowDeny)).Distinct().ToList();

    /// <summary>
    /// The layers of a player: own nodes, then the groups (explicit ones, "admin" for the legacy admin list), each with
    /// its inherited groups depth-first (cycles and repeats skipped), "default" last.
    /// </summary>
    public PermissionSet Resolve(string playerId, bool legacyAdmin)
    {
        var layers = new List<IReadOnlyList<string>>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        PlayerPermissions p = null;
        if (!string.IsNullOrEmpty(playerId)) Players.TryGetValue(playerId, out p);
        if (p != null && p.Permissions.Count > 0) layers.Add(p.Permissions);
        var roots = new List<string>(p?.Groups ?? new());
        if (legacyAdmin) roots.Add(PermissionNodes.AdminGroup);
        foreach (var g in roots) AddGroup(g, layers, seen);
        AddGroup(PermissionNodes.DefaultGroup, layers, seen);
        var groups = seen.ToList();
        return new PermissionSet(layers, groups);
    }

    /// <summary>Layers of a group alone (/perms @gruppe).</summary>
    public PermissionSet ResolveGroup(string group)
    {
        var layers = new List<IReadOnlyList<string>>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        AddGroup(group, layers, seen);
        return new PermissionSet(layers, seen.ToList());
    }

    void AddGroup(string name, List<IReadOnlyList<string>> layers, HashSet<string> seen)
    {
        if (name == null || !Groups.TryGetValue(name, out var g) || !seen.Add(name) || seen.Count > 32) return;
        if (g.Permissions.Count > 0) layers.Add(g.Permissions);
        foreach (var parent in g.Inherits) AddGroup(parent, layers, seen);
    }

    /// <summary>The entry of a player (created on demand).</summary>
    public PlayerPermissions Player(string playerId)
    {
        if (!Players.TryGetValue(playerId, out var p)) Players[playerId] = p = new PlayerPermissions();
        return p;
    }
}

/// <summary>The effective permissions of one player: ordered layers of patterns (see the file header).</summary>
public sealed class PermissionSet
{
    readonly List<IReadOnlyList<string>> _layers;

    /// <summary>Nobody's set: nothing allowed.</summary>
    public static readonly PermissionSet None = new(new List<IReadOnlyList<string>>(), new List<string>());
    /// <summary>Everything allowed (owner of the world, console).</summary>
    public static readonly PermissionSet Everything = new(new List<IReadOnlyList<string>> { new[] { PermissionNodes.All } }, new List<string> { PermissionNodes.AdminGroup });

    /// <summary>Groups the set came from (with inherited ones).</summary>
    public IReadOnlyList<string> Groups { get; }

    public PermissionSet(List<IReadOnlyList<string>> layers, List<string> groups)
    {
        _layers = layers ?? new();
        Groups = groups ?? new();
    }

    /// <summary>A flat set from a list of patterns (the client's own set as the server sent it, tests).</summary>
    public static PermissionSet Of(IEnumerable<string> patterns) =>
        new(new List<IReadOnlyList<string>> { (patterns ?? Enumerable.Empty<string>()).Select(PermissionNodes.Clean).Where(x => x != null).ToList() }, new List<string>());

    /// <summary>True when the node is allowed (first deciding layer; most specific pattern; denial wins a tie).</summary>
    public bool Has(string node) => Decide(node) == true;

    /// <summary>True/false from the first layer with a matching pattern; null when no pattern matches.</summary>
    public bool? Decide(string node)
    {
        node = PermissionNodes.Clean(node);
        if (node == null) return null;
        foreach (var layer in _layers)
        {
            int best = -1;
            bool allow = false;
            foreach (var raw in layer)
            {
                bool deny = raw.StartsWith("-");
                int m = PermissionNodes.Match(deny ? raw[1..] : raw, node);
                if (m < 0) continue;
                if (m > best || (m == best && deny))
                {
                    best = m;
                    allow = !deny;
                }
            }
            if (best >= 0) return allow;
        }
        return null;
    }

    /// <summary>All patterns, in checking order (sent to the client, /perms).</summary>
    public List<string> Flatten()
    {
        var list = new List<string>();
        foreach (var layer in _layers)
            foreach (var p in layer)
                if (!list.Contains(p)) list.Add(p);
        return list;
    }
}
