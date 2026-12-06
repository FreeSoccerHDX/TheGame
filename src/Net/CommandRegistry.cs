using System;
using System.Collections.Generic;
using System.Linq;

namespace ModularSandbox.Net;

// 0.31 command registry (chat/admin feedback): every chat command with name, aliases, usage, German description, the
// permission node it needs and completers for its arguments. The game registers its own commands
// (GameAuthority.Commands.cs); mods register theirs through the script API (game.register_command) or
// CommandRegistry.Register from C#. The authority sends every player the commands it may use (CommandListEvent);
// the chat line completes from that list (ChatCompletion), /hilfe pages through it (HelpPages). Godot-free.

/// <summary>Completer keys the client resolves itself (players, items, weather) or gets from the server (Values).</summary>
public static class Completers
{
    /// <summary>Connected players by name.</summary>
    public const string Player = "player";
    /// <summary>Item ids without "item." ("bread").</summary>
    public const string Item = "item";
    /// <summary>Weather keys (klar, regen, …, auto).</summary>
    public const string Weather = "weather";
    /// <summary>Times of day (06:00 …).</summary>
    public const string Time = "time";
    /// <summary>Command names the player may use.</summary>
    public const string Command = "command";
    /// <summary>Permission groups (server list, "@name").</summary>
    public const string Group = "group";
    /// <summary>Known permission nodes and groups ("@admin") (server list).</summary>
    public const string Permission = "permission";
    /// <summary>Banned players (server list).</summary>
    public const string Banned = "banned";

    public static readonly string[] WeatherKeys = { "klar", "bewölkt", "nebel", "regen", "gewitter", "schnee", "auto" };
    public static readonly string[] Times = { "06:00", "08:00", "12:00", "18:00", "21:00", "00:00" };
}

/// <summary>One argument of a command. <paramref name="Options"/> = fixed choices (used when the completer is null).</summary>
public sealed record CommandArg(string Name, string Completer = null, bool Optional = false, List<string> Options = null, bool Rest = false);

/// <summary>What a command handler gets.</summary>
public sealed class CommandContext
{
    public int NetId { get; init; }
    public string Name { get; init; }
    /// <summary>The whole line as typed.</summary>
    public string Line { get; init; }
    /// <summary>Tokens after the command name.</summary>
    public IReadOnlyList<string> Args { get; init; }
    /// <summary>Runs with server rights (console, RunAsServer click).</summary>
    public bool AsServer { get; init; }
}

/// <summary>A registered command.</summary>
public sealed class CommandSpec
{
    /// <summary>Lower-case name without "/".</summary>
    public string Name { get; init; }
    public IReadOnlyList<string> Aliases { get; init; } = Array.Empty<string>();
    /// <summary>"/kick &lt;Spieler&gt; [Grund]".</summary>
    public string Usage { get; init; }
    /// <summary>Short German description (one line in /hilfe).</summary>
    public string Description { get; init; }
    /// <summary>Longer German help (/hilfe &lt;befehl&gt;); empty = the description.</summary>
    public string Details { get; init; } = "";
    /// <summary>Permission node ("game.command.kick", "mymod.command.dance").</summary>
    public string Permission { get; init; }
    public IReadOnlyList<CommandArg> Args { get; init; } = Array.Empty<CommandArg>();
    /// <summary>"game" or the mod id that registered it.</summary>
    public string Owner { get; init; } = "game";
    /// <summary>Everybody may use it unless a pattern denies the permission (mod commands for all players).</summary>
    public bool Public { get; init; }
    /// <summary>
    /// Handler of a registered command (mods): returns the German reply ("" = none). Built-in commands of the game are
    /// handled by GameAuthority.RunCommand and leave this null.
    /// </summary>
    public Func<CommandContext, (string Reply, bool Error)> Handler { get; init; }

    public CommandInfo Info() => new(Name, Aliases.ToList(), Usage, Description, Args.ToList(), Owner);
}

/// <summary>A command as the client sees it (CommandListEvent): enough for completion and /hilfe.</summary>
public sealed record CommandInfo(string Name, List<string> Aliases, string Usage, string Description, List<CommandArg> Args, string Owner = "game");

/// <summary>All commands of a world (authority side).</summary>
public sealed class CommandRegistry
{
    readonly Dictionary<string, CommandSpec> _byName = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, string> _aliases = new(StringComparer.OrdinalIgnoreCase);
    readonly List<CommandSpec> _ordered = new();

    public IReadOnlyList<CommandSpec> All => _ordered;
    /// <summary>Raised after Register/Unregister (the authority resends the command lists).</summary>
    public event Action Changed;

    /// <summary>
    /// Registers a command; null = done, else the German problem (name taken, bad permission). Mods (owner ≠ "game")
    /// must use a permission in their own namespace "&lt;modid&gt;." and cannot take names or aliases of other commands.
    /// </summary>
    public string Register(CommandSpec spec)
    {
        if (spec == null) return "Kein Befehl angegeben.";
        string name = Clean(spec.Name);
        if (name == null) return $"Ungültiger Befehlsname „{spec.Name}“ (nur a–z, 0–9, _ und -, höchstens 24 Zeichen).";
        string owner = string.IsNullOrWhiteSpace(spec.Owner) ? "game" : spec.Owner.Trim().ToLowerInvariant();
        string perm = PermissionNodes.Clean(spec.Permission) ?? (owner == "game" ? PermissionNodes.Command(name) : PermissionNodes.ModCommand(owner, name));
        if (!PermissionNodes.IsValid(perm, false) || perm.Contains('*')) return $"Ungültiges Recht „{perm}“.";
        if (owner != "game" && !perm.StartsWith(PermissionNodes.Clean(owner) + ".")) return $"Das Recht von /{name} muss mit „{owner}.“ beginnen.";
        if (Find(name) is { } taken && !string.Equals(taken.Owner, owner, StringComparison.OrdinalIgnoreCase))
            return $"/{name} gibt es schon (von {taken.Owner}).";
        var aliases = (spec.Aliases ?? Array.Empty<string>()).Select(Clean).Where(a => a != null && a != name).Distinct().ToList();
        foreach (var a in aliases)
            if (Find(a) is { } t && !string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase)) return $"/{a} gibt es schon (von {t.Owner}).";
        var clean = new CommandSpec
        {
            Name = name,
            Aliases = aliases,
            Usage = string.IsNullOrWhiteSpace(spec.Usage) ? "/" + name : spec.Usage.Trim(),
            Description = string.IsNullOrWhiteSpace(spec.Description) ? "(ohne Beschreibung)" : spec.Description.Trim(),
            Details = spec.Details ?? "",
            Permission = perm,
            Args = (spec.Args ?? Array.Empty<CommandArg>()).Where(a => a != null).Take(8).ToList(),
            Owner = owner,
            Public = spec.Public,
            Handler = spec.Handler,
        };
        Remove(name);
        _byName[name] = clean;
        _ordered.Add(clean);
        foreach (var a in aliases) _aliases[a] = name;
        Changed?.Invoke();
        return null;
    }

    /// <summary>Removes a command (and its aliases); false if unknown.</summary>
    public bool Unregister(string name)
    {
        if (!Remove(Clean(name))) return false;
        Changed?.Invoke();
        return true;
    }

    /// <summary>Removes every command of a mod; returns how many.</summary>
    public int UnregisterOwner(string owner)
    {
        var list = _ordered.Where(c => string.Equals(c.Owner, owner, StringComparison.OrdinalIgnoreCase)).Select(c => c.Name).ToList();
        foreach (var n in list) Remove(n);
        if (list.Count > 0) Changed?.Invoke();
        return list.Count;
    }

    bool Remove(string name)
    {
        if (name == null || !_byName.Remove(name, out var old)) return false;
        _ordered.Remove(old);
        foreach (var a in old.Aliases) _aliases.Remove(a);
        return true;
    }

    /// <summary>The command by name or alias (case-insensitive, with or without "/"); null if unknown.</summary>
    public CommandSpec Find(string nameOrAlias)
    {
        string n = (nameOrAlias ?? "").Trim().TrimStart('/');
        if (n.Length == 0) return null;
        if (_byName.TryGetValue(n, out var c)) return c;
        return _aliases.TryGetValue(n, out var real) && _byName.TryGetValue(real, out c) ? c : null;
    }

    /// <summary>The commands a permission set allows, sorted by name.</summary>
    public List<CommandSpec> Allowed(PermissionSet set) =>
        _ordered.Where(c => May(set, c)).OrderBy(c => c.Name, StringComparer.Ordinal).ToList();

    /// <summary>The permission check of one command: its node is allowed, or it is public and not denied.</summary>
    public static bool May(PermissionSet set, CommandSpec c) =>
        set != null && c != null && (set.Decide(c.Permission) ?? c.Public);

    static string Clean(string name)
    {
        name = (name ?? "").Trim().TrimStart('/').ToLowerInvariant();
        if (name.Length == 0 || name.Length > 24) return null;
        foreach (char c in name)
            if (!(c is >= 'a' and <= 'z' or >= '0' and <= '9' or '_' or '-' or '?' or 'ä' or 'ö' or 'ü' or 'ß')) return null;
        return name;
    }
}

/// <summary>One suggestion of the chat line: the full new line and what the popup shows.</summary>
public sealed record Suggestion(string Line, string Label, string Detail);

/// <summary>
/// Completion of the chat line (client side, also tests): the first word completes to command names and aliases of the
/// player's command list, later words to the argument's completer (players, items, weather, server lists, options).
/// </summary>
public static class ChatCompletion
{
    public const int MaxSuggestions = 30;

    /// <summary>
    /// Suggestions for <paramref name="line"/> (completes the last word). <paramref name="values"/> gives the values of a
    /// completer key (null = none). Plain chat (no "/") has none.
    /// </summary>
    public static List<Suggestion> Complete(string line, IReadOnlyList<CommandInfo> commands, Func<string, IEnumerable<string>> values)
    {
        var result = new List<Suggestion>();
        line ??= "";
        if (!line.StartsWith("/") || commands == null) return result;
        int lastSpace = line.LastIndexOf(' ');
        string head = lastSpace < 0 ? "" : line[..(lastSpace + 1)];
        string word = lastSpace < 0 ? line[1..] : line[(lastSpace + 1)..];
        if (lastSpace < 0)
        {
            // Command names first, then aliases ("/hil" → /hilfe).
            foreach (var c in commands.OrderBy(c => c.Name, StringComparer.Ordinal))
            {
                if (c.Name.StartsWith(word, StringComparison.OrdinalIgnoreCase))
                    result.Add(new Suggestion("/" + c.Name + " ", "/" + c.Name, c.Description));
            }
            foreach (var c in commands.OrderBy(c => c.Name, StringComparer.Ordinal))
                foreach (var a in c.Aliases ?? new())
                    if (word.Length > 0 && a.StartsWith(word, StringComparison.OrdinalIgnoreCase) && !c.Name.StartsWith(word, StringComparison.OrdinalIgnoreCase))
                        result.Add(new Suggestion("/" + a + " ", "/" + a, $"= /{c.Name} – {c.Description}"));
            return result.Take(MaxSuggestions).ToList();
        }
        var tokens = AdminCommands.Tokenize(line[..lastSpace]);
        if (tokens.Count == 0) return result;
        var cmd = Find(commands, tokens[0]);
        if (cmd == null) return result;
        int argIndex = tokens.Count - 1;
        var args = cmd.Args ?? new();
        if (args.Count == 0) return result;
        CommandArg arg = argIndex < args.Count ? args[argIndex] : args[^1].Rest ? args[^1] : null;
        if (arg == null) return result;
        IEnumerable<string> pool = arg.Options ?? (arg.Completer != null ? values?.Invoke(arg.Completer) : null) ?? Enumerable.Empty<string>();
        foreach (var v in pool.Where(v => !string.IsNullOrEmpty(v)).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!v.StartsWith(word, StringComparison.OrdinalIgnoreCase) && !(word.Length >= 3 && v.Contains(word, StringComparison.OrdinalIgnoreCase))) continue;
            string shown = v.Contains(' ') ? $"\"{v}\"" : v;
            result.Add(new Suggestion(head + shown + " ", v, arg.Name));
        }
        // Prefix matches before "contains" matches.
        return result.OrderBy(s => s.Label.StartsWith(word, StringComparison.OrdinalIgnoreCase) ? 0 : 1).ThenBy(s => s.Label, StringComparer.OrdinalIgnoreCase)
            .Take(MaxSuggestions).ToList();
    }

    /// <summary>The usage hint for the line ("/kick &lt;Spieler&gt; [Grund]"), or null.</summary>
    public static CommandInfo Current(string line, IReadOnlyList<CommandInfo> commands)
    {
        if (string.IsNullOrEmpty(line) || !line.StartsWith("/") || !line.Contains(' ')) return null;
        var t = AdminCommands.Tokenize(line);
        return t.Count == 0 ? null : Find(commands, t[0]);
    }

    public static CommandInfo Find(IReadOnlyList<CommandInfo> commands, string token)
    {
        string n = (token ?? "").TrimStart('/');
        return commands?.FirstOrDefault(c => string.Equals(c.Name, n, StringComparison.OrdinalIgnoreCase))
               ?? commands?.FirstOrDefault(c => c.Aliases?.Any(a => string.Equals(a, n, StringComparison.OrdinalIgnoreCase)) == true);
    }
}

/// <summary>/hilfe: one command per line, pages with clickable "« Zurück" / "Weiter »", and the details of one command.</summary>
public static class HelpPages
{
    public const int PerPage = 8;

    public static int PageCount(int commands) => Math.Max(1, (commands + PerPage - 1) / PerPage);

    /// <summary>The lines of page <paramref name="page"/> (1-based, clamped): header, one line per command, footer.</summary>
    public static List<List<ChatPart>> Page(IReadOnlyList<CommandSpec> commands, int page, string helpCommand = "hilfe")
    {
        int pages = PageCount(commands.Count);
        page = Math.Clamp(page, 1, pages);
        var lines = new List<List<ChatPart>>
        {
            new ChatBuilder().Text($"Befehle – Seite {page}/{pages}", "#e8c860", bold: true)
                .Text($" · /{helpCommand} <Befehl> erklärt einen", "#9aa4aa").Build(),
        };
        foreach (var c in commands.Skip((page - 1) * PerPage).Take(PerPage))
        {
            string hover = c.Usage + "\n" + c.Description + (c.Aliases.Count > 0 ? "\nAuch: " + string.Join(", ", c.Aliases.Select(a => "/" + a)) : "")
                           + (c.Owner != "game" ? $"\nMod: {c.Owner}" : "");
            lines.Add(new ChatBuilder().Suggest("/" + c.Name, "/" + c.Name + " ", hover, "#60d0d0").Text(" – " + c.Description).Build());
        }
        var footer = new ChatBuilder();
        if (page > 1) footer.Run("« Zurück", $"/{helpCommand} {page - 1}", $"Seite {page - 1} zeigen", bold: true);
        else footer.Text("« Zurück", "#5a6066");
        footer.Text($"   Seite {page} von {pages}   ", "#9aa4aa");
        if (page < pages) footer.Run("Weiter »", $"/{helpCommand} {page + 1}", $"Seite {page + 1} zeigen", bold: true);
        else footer.Text("Weiter »", "#5a6066");
        lines.Add(footer.Build());
        return lines;
    }

    /// <summary>The details of one command (usage, description, aliases, arguments, permission).</summary>
    public static List<ChatPart> Details(CommandSpec c)
    {
        var b = new ChatBuilder()
            .Suggest(c.Usage, "/" + c.Name + " ", "Klicken: in die Chatzeile", "#60d0d0")
            .Text(" – " + (string.IsNullOrWhiteSpace(c.Details) ? c.Description : c.Details));
        if (c.Aliases.Count > 0) b.Text(" · Auch: " + string.Join(", ", c.Aliases.Select(a => "/" + a)), "#9aa4aa");
        b.Text(" · Recht: ", "#9aa4aa").Copy(c.Permission, c.Permission, "Klicken: Recht kopieren", "#b080e0");
        if (c.Owner != "game") b.Text($" · Mod: {c.Owner}", "#9aa4aa");
        return b.Build();
    }
}
