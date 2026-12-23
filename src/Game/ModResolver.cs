using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Gnomeworks.Game;

// 0.18 (roadmap stage 44): mod manager rules. Which installed mods are switched on (a selection per
// world or the default profile), which of them can load (dependencies, versions, conflicts, cycles,
// game version), in which order (topological; ties by the player's order, then by id), and the data
// check of the loaded ones. Pure C#; the Godot side is Core/ModLoader*.cs and UI/ModManagerWindow.cs.

/// <summary>On/off of one mod in a selection.</summary>
public sealed class ModChoice
{
    public string Id { get; set; }
    public bool Enabled { get; set; } = true;
}

/// <summary>
/// Which mods are on, in the player's order. Saved as the default profile (next to settings.json) and
/// per world (mods.json in the world folder). Mods not listed use their mod.json "enabled" when
/// <see cref="NewModsEnabled"/> is true (default profile), else they are off (a world keeps its set).
/// </summary>
public sealed class ModSelection
{
    public const string FileName = "mods.json";

    public List<ModChoice> Mods { get; set; } = new();
    public bool NewModsEnabled { get; set; } = true;

    public ModChoice Find(string id) => Mods.FirstOrDefault(m => string.Equals(m.Id, id, StringComparison.OrdinalIgnoreCase));

    public bool IsEnabled(string id, bool manifestDefault) => Find(id) is { } c ? c.Enabled : NewModsEnabled && manifestDefault;

    /// <summary>Position in the player's order (int.MaxValue when not listed).</summary>
    public int OrderOf(string id)
    {
        int i = Mods.FindIndex(m => string.Equals(m.Id, id, StringComparison.OrdinalIgnoreCase));
        return i < 0 ? int.MaxValue : i;
    }

    public void Set(string id, bool enabled)
    {
        if (Find(id) is { } c) c.Enabled = enabled;
        else Mods.Add(new ModChoice { Id = id, Enabled = enabled });
    }

    /// <summary>Moves a mod one place up (-1) or down (+1) in the player's order; unlisted mods are listed first.</summary>
    public void Move(string id, int delta, IReadOnlyList<ModEntry> display)
    {
        Materialize(display);
        int at = Mods.FindIndex(m => string.Equals(m.Id, id, StringComparison.OrdinalIgnoreCase));
        int to = at + delta;
        if (at < 0 || to < 0 || to >= Mods.Count) return;
        (Mods[at], Mods[to]) = (Mods[to], Mods[at]);
    }

    /// <summary>
    /// Lists every mod of <paramref name="display"/> (the resolved order the player sees) in that order,
    /// so a later Set or Move does not shift unlisted mods. Choices of mods not shown stay at the end.
    /// </summary>
    public void Materialize(IReadOnlyList<ModEntry> display)
    {
        var list = new List<ModChoice>();
        foreach (var e in display)
        {
            if (list.Any(c => string.Equals(c.Id, e.Id, StringComparison.OrdinalIgnoreCase))) continue;
            list.Add(Find(e.Id) ?? new ModChoice { Id = e.Id, Enabled = e.Enabled });
        }
        list.AddRange(Mods.Where(m => !list.Contains(m)));
        Mods = list;
    }

    public ModSelection Clone() => new() { NewModsEnabled = NewModsEnabled, Mods = Mods.Select(m => new ModChoice { Id = m.Id, Enabled = m.Enabled }).ToList() };

    /// <summary>A selection that switches on exactly the given mods in this order (everything else off).</summary>
    public static ModSelection Exactly(IEnumerable<string> ids) =>
        new() { NewModsEnabled = false, Mods = ids.Select(i => new ModChoice { Id = i, Enabled = true }).ToList() };

    public string ToJson() => JsonSerializer.Serialize(this, GameJson.WriteIndented);

    public static ModSelection FromJson(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            var s = JsonSerializer.Deserialize<ModSelection>(GameJson.StripBom(json), GameJson.Read);
            if (s == null) return null;
            s.Mods = (s.Mods ?? new List<ModChoice>()).Where(m => m != null && ModRules.IsValidId(m.Id?.Trim())).ToList();
            foreach (var m in s.Mods) m.Id = m.Id.Trim();
            return s;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

public enum ModStatus { Active, Disabled, Error }

/// <summary>One installed mod as the mod manager shows it.</summary>
public sealed class ModEntry
{
    public string Id { get; init; }
    public ModSource Source { get; init; }
    /// <summary>Null when mod.json is broken.</summary>
    public ModDescriptor Manifest { get; init; }
    public ModManifestInfo Info { get; init; } = new();
    public bool Enabled { get; set; }
    public ModStatus Status { get; set; }
    public List<ModMessage> Messages { get; } = new();
    /// <summary>Position in the load order (-1 when not loaded).</summary>
    public int LoadIndex { get; set; } = -1;
    public string Hash { get; set; } = "";
    public LoadedMod Loaded { get; set; }

    public string Name => Manifest?.Name ?? Id;
    public string Version => Manifest?.Version ?? "?";
    public string Author => Info.Author ?? "";
    public string Description => Manifest?.Description ?? "";
    public string ManifestFile => Source?.Folder == null ? "mod.json" : System.IO.Path.Combine(Source.Folder, "mod.json").Replace('\\', '/');
    public int ErrorCount => Messages.Count(m => m.Severity == ModSeverity.Error);
    public int WarningCount => Messages.Count(m => m.Severity == ModSeverity.Warning);

    /// <summary>German status text: "aktiv", "aktiv · 2 Warnungen", "deaktiviert", "Fehler".</summary>
    public string StatusText => Status switch
    {
        ModStatus.Active when ErrorCount + WarningCount > 0 => "aktiv · " + string.Join(", ", new[]
        {
            ErrorCount > 0 ? $"{ErrorCount} Fehler in Daten" : null,
            WarningCount > 0 ? $"{WarningCount} {(WarningCount == 1 ? "Warnung" : "Warnungen")}" : null,
        }.Where(s => s != null)),
        ModStatus.Active => "aktiv",
        ModStatus.Disabled => "deaktiviert",
        _ => "Fehler",
    };

    public ModRef Ref => new(Id, Version, Hash, Name);
    public override string ToString() => $"{Id} {Version} {Status}";
}

/// <summary>The result of <see cref="ModResolver.Resolve"/>.</summary>
public sealed class ModResolution
{
    /// <summary>Every installed mod: loaded ones in load order first, then the others (player's order, then id).</summary>
    public List<ModEntry> Entries { get; } = new();
    /// <summary>The mods to load, in load order.</summary>
    public List<LoadedMod> Active { get; } = new();
    public IEnumerable<ModMessage> Messages => Entries.SelectMany(e => e.Messages);

    public ModEntry Get(string id) => Entries.FirstOrDefault(e => string.Equals(e.Id, id, StringComparison.OrdinalIgnoreCase));

    /// <summary>"a → b → c" (load order), "keine" when empty.</summary>
    public string OrderText => Active.Count == 0 ? "keine" : string.Join(" → ", Active.Select(m => m.Id));

    /// <summary>
    /// Dependency tree of a mod as indented German lines ("chain.addon 1.0.0", "  └ benötigt chain.base >=1.0: 1.0.0 aktiv").
    /// </summary>
    public List<string> DependencyTree(string id, int maxDepth = 6)
    {
        var lines = new List<string>();
        var root = Get(id);
        if (root == null) return lines;
        lines.Add($"{root.Name} {root.Version}");
        Walk(root, 1, new HashSet<string>(StringComparer.OrdinalIgnoreCase) { root.Id });
        if (root.Info.Conflicts.Count > 0)
            foreach (var c in root.Info.Conflicts) lines.Add($"  ✕ verträgt sich nicht mit {c} – {StateOf(c.Id)}");
        if (lines.Count == 1) lines.Add("  (keine Abhängigkeiten)");
        return lines;

        void Walk(ModEntry e, int depth, HashSet<string> path)
        {
            if (depth > maxDepth) return;
            foreach (var (dep, optional) in e.Info.Dependencies.Select(d => (d, false)).Concat(e.Info.OptionalDependencies.Select(d => (d, true))))
            {
                string pad = new string(' ', depth * 2);
                string kind = optional ? "optional" : "benötigt";
                lines.Add($"{pad}└ {kind} {dep} – {StateOf(dep.Id, dep.Range)}");
                var child = Get(dep.Id);
                if (child == null) continue;
                if (!path.Add(child.Id))
                {
                    lines.Add($"{pad}  ↺ Kreis");
                    continue;
                }
                Walk(child, depth + 1, path);
                path.Remove(child.Id);
            }
        }

        string StateOf(string depId, VersionRange range = null)
        {
            var d = Get(depId);
            if (d == null) return "nicht installiert";
            string v = d.Version;
            if (range != null && !range.Contains(v)) return $"{v} installiert, passt nicht";
            return $"{v} {(d.Status == ModStatus.Active ? "aktiv" : d.Status == ModStatus.Disabled ? "deaktiviert" : "Fehler")}";
        }
    }
}

/// <summary>Resolver of the mod manager.</summary>
public static class ModResolver
{
    /// <summary>
    /// Resolves the installed <paramref name="sources"/> for a <paramref name="selection"/> (null =
    /// every mod with "enabled": true in its mod.json). <paramref name="gameVersion"/> is checked
    /// against "gameVersion" ranges (null = skip). <paramref name="baseData"/> (file name → text of the
    /// game's data file) enables the data check; null = no data check.
    /// </summary>
    public static ModResolution Resolve(IEnumerable<ModSource> sources, ModSelection selection, string gameVersion,
        IReadOnlyDictionary<string, string> baseData = null)
    {
        var result = new ModResolution();
        var byId = new Dictionary<string, ModEntry>(StringComparer.OrdinalIgnoreCase);
        var broken = new List<ModEntry>();

        // ---- manifests (user folder wins over bundled)
        foreach (var src in sources.OrderBy(s => s.Origin == "user" ? 1 : 0))
        {
            var entry = ReadEntry(src);
            if (entry.Manifest == null)
            {
                broken.Add(entry);
                continue;
            }
            if (byId.TryGetValue(entry.Id, out var older))
                entry.Messages.Add(new ModMessage(ModSeverity.Info, entry.Id, $"auch in {older.Source?.Folder} installiert; verwendet wird {src.Folder}"));
            entry.Manifest.Enabled = src.EnabledOverride ?? entry.Manifest.Enabled;
            byId[entry.Id] = entry;
        }
        foreach (var e in byId.Values)
        {
            e.Enabled = selection?.IsEnabled(e.Id, e.Manifest.Enabled) ?? e.Manifest.Enabled;
            e.Status = e.Enabled ? ModStatus.Active : ModStatus.Disabled;
            if (e.ErrorCount > 0 && e.Enabled) e.Status = ModStatus.Error; // bad ranges in mod.json
            var files = e.Source.DataFiles.Where(kv => ModRules.WrapperKey(kv.Key) != null).ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.OrdinalIgnoreCase);
            e.Hash = ModRules.Hash(e.Manifest, ScriptRules.WithScripts(files, e.Source)); // 0.18: scripts count too
        }
        foreach (var b in broken)
        {
            b.Enabled = selection?.IsEnabled(b.Id, true) ?? true;
            b.Status = ModStatus.Error;
        }

        bool Live(ModEntry e) => e.Status == ModStatus.Active;
        void Fail(ModEntry e, string text, int line = 0)
        {
            e.Status = ModStatus.Error;
            e.Messages.Add(new ModMessage(ModSeverity.Error, e.Id, text, e.ManifestFile, line));
        }

        // ---- game version, then dependencies until nothing changes
        foreach (var e in byId.Values.Where(Live).ToList())
        {
            if (gameVersion != null && e.Info.GameVersion is { } gv && !gv.Contains(gameVersion))
                Fail(e, $"benötigt Spielversion {gv.Text}, installiert ist {gameVersion}", ModManifestInfo.LineOf(e.Source.ManifestJson, "gameVersion"));
        }
        CheckDependencies();

        // ---- conflicts (the mod that declares the conflict is not loaded)
        foreach (var e in byId.Values.Where(Live).OrderBy(x => x.Id, StringComparer.Ordinal).ToList())
        {
            if (!Live(e)) continue;
            foreach (var c in e.Info.Conflicts)
            {
                if (!byId.TryGetValue(c.Id, out var other) || !Live(other) || other == e || !c.Range.Contains(other.Version)) continue;
                Fail(e, $"Konflikt: verträgt sich nicht mit „{other.Name}“ ({other.Id}) {other.Version} – eine der beiden Mods deaktivieren", c.Line);
                break;
            }
        }
        CheckDependencies();

        // ---- cycles of required dependencies
        var live = byId.Values.Where(Live).ToList();
        foreach (var cycle in Cycles(live, e => e.Info.Dependencies.Select(d => d.Id)))
        {
            string text = string.Join(" → ", cycle.Append(cycle[0]));
            foreach (var id in cycle) Fail(byId[id], $"Abhängigkeitskreis: {text}", byId[id].Info.Dependencies.FirstOrDefault(d => cycle.Contains(d.Id, StringComparer.OrdinalIgnoreCase))?.Line ?? 0);
        }
        CheckDependencies();

        // ---- load order
        var ordered = Order(byId.Values.Where(Live).ToList(), selection, byId);
        for (int i = 0; i < ordered.Count; i++)
        {
            var e = ordered[i];
            e.LoadIndex = i;
            foreach (var name in e.Source.DataFiles.Keys)
            {
                if (ModRules.WrapperKey(name) == null)
                    e.Messages.Add(new ModMessage(ModSeverity.Warning, e.Id, $"data/{name} ist keine bekannte Datendatei und wird ignoriert", "data/" + name));
            }
            e.Loaded = new LoadedMod { Manifest = e.Manifest, Source = e.Source, Hash = e.Hash };
            result.Active.Add(e.Loaded);
        }

        // ---- data check
        if (baseData != null)
        {
            var known = new ModIdIndex();
            foreach (var (file, text) in baseData) known.AddFile(file, text, isBase: true);
            foreach (var e in ordered)
                foreach (var (file, text) in e.Source.DataFiles) known.AddFile(file, text, isBase: false);
            foreach (var e in ordered)
                foreach (var (file, text) in e.Source.DataFiles.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase))
                {
                    try
                    {
                        ModValidator.ValidateFile(e.Id, file, text, known, e.Messages);
                    }
                    catch (Exception x) when (x is InvalidOperationException or ArgumentException or FormatException)
                    {
                        // e.g. a property name twice in one object
                        e.Messages.Add(new ModMessage(ModSeverity.Error, e.Id, $"data/{file} kann nicht gelesen werden ({x.Message})", "data/" + file));
                    }
                }
        }

        result.Entries.AddRange(ordered);
        result.Entries.AddRange(byId.Values.Concat(broken).Where(e => e.LoadIndex < 0)
            .OrderBy(e => selection?.OrderOf(e.Id) ?? int.MaxValue).ThenBy(e => e.Id, StringComparer.Ordinal));
        return result;

        void CheckDependencies()
        {
            bool changed = true;
            while (changed)
            {
                changed = false;
                foreach (var e in byId.Values.Where(Live).OrderBy(x => x.Id, StringComparer.Ordinal))
                {
                    foreach (var d in e.Info.Dependencies)
                    {
                        string problem = null;
                        if (!byId.TryGetValue(d.Id, out var dep))
                            problem = $"Fehlende Abhängigkeit: „{d.Id}“ ({d.Range.Describe()}) ist nicht installiert";
                        else if (!d.Range.Contains(dep.Version))
                            problem = $"Falsche Version: „{dep.Name}“ ({dep.Id}) ist {dep.Version}, benötigt wird {d.Range.Text}";
                        else if (dep.Status == ModStatus.Disabled)
                            problem = $"Abhängigkeit „{dep.Name}“ ({dep.Id}) ist deaktiviert";
                        else if (dep.Status == ModStatus.Error)
                            problem = $"Abhängigkeit „{dep.Name}“ ({dep.Id}) hat Fehler und wird nicht geladen";
                        if (problem == null) continue;
                        Fail(e, problem, d.Line);
                        changed = true;
                        break;
                    }
                    if (changed) break;
                }
            }
            foreach (var e in byId.Values.Where(Live))
            {
                foreach (var d in e.Info.OptionalDependencies)
                {
                    if (byId.TryGetValue(d.Id, out var dep) && Live(dep) && !d.Range.Contains(dep.Version)
                        && !e.Messages.Any(m => m.Text.Contains($"({dep.Id}) ist {dep.Version}")))
                        e.Messages.Add(new ModMessage(ModSeverity.Warning, e.Id, $"Optionale Abhängigkeit „{dep.Name}“ ({dep.Id}) ist {dep.Version}, erwartet wird {d.Range.Text}", e.ManifestFile, d.Line));
                }
            }
        }
    }

    static ModEntry ReadEntry(ModSource src)
    {
        string folderName = System.IO.Path.GetFileName((src.Folder ?? "").TrimEnd('/', '\\'));
        string file = src.Folder == null ? "mod.json" : System.IO.Path.Combine(src.Folder, "mod.json").Replace('\\', '/');
        string fallbackId = ModRules.IsValidId(folderName) ? folderName : "?" + folderName;
        var messages = new List<ModMessage>();
        if (string.IsNullOrWhiteSpace(src.ManifestJson))
            return Broken("mod.json fehlt oder ist leer", 0);
        try
        {
            using var _ = JsonDocument.Parse(GameJson.StripBom(src.ManifestJson), GameJson.Document);
        }
        catch (JsonException e)
        {
            int line = (int)(e.LineNumber ?? -1) + 1;
            long col = (e.BytePositionInLine ?? -1) + 1;
            return Broken($"mod.json ist kein gültiges JSON{(line > 0 ? $" (Zeile {line}, Zeichen {col})" : "")}", Math.Max(0, line));
        }
        var warnings = new List<string>();
        ModDescriptor m;
        try
        {
            m = ModRules.ParseManifest(src.ManifestJson, file, warnings);
        }
        catch (Exception e) when (e is InvalidOperationException or NotSupportedException or ArgumentException)
        {
            m = null;
            warnings.Add(e.Message);
        }
        if (m == null)
        {
            bool badType = warnings.Any(w => !w.Contains("valid id"));
            return Broken(badType ? $"mod.json hat Felder mit falschem Typ ({string.Join("; ", warnings)})" : "mod.json hat keine gültige „id“ (Buchstaben, Ziffern, . _ -; höchstens 64 Zeichen)",
                ModManifestInfo.LineOf(src.ManifestJson, "id"));
        }
        ModManifestInfo info;
        try
        {
            info = ModManifestInfo.Parse(src.ManifestJson, m.Id, file, messages);
        }
        catch (Exception x) when (x is InvalidOperationException or ArgumentException or FormatException)
        {
            return Broken($"mod.json kann nicht gelesen werden ({x.Message})", 0);
        }
        var entry = new ModEntry { Id = m.Id, Source = src, Manifest = m, Info = info };
        entry.Messages.AddRange(messages);
        return entry;

        ModEntry Broken(string text, int line)
        {
            var b = new ModEntry { Id = fallbackId, Source = src, Manifest = null };
            b.Messages.Add(new ModMessage(ModSeverity.Error, fallbackId, text, file, line));
            return b;
        }
    }

    /// <summary>Strongly connected groups with more than one mod (or a mod that needs itself), each as a path.</summary>
    static List<List<string>> Cycles(List<ModEntry> mods, Func<ModEntry, IEnumerable<string>> edges)
    {
        var ids = mods.ToDictionary(m => m.Id, StringComparer.OrdinalIgnoreCase);
        var index = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var low = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var stack = new Stack<string>();
        var onStack = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<List<string>>();
        int counter = 0;
        foreach (var m in mods.OrderBy(m => m.Id, StringComparer.Ordinal))
            if (!index.ContainsKey(m.Id)) Visit(m.Id);
        return result;

        void Visit(string v)
        {
            index[v] = low[v] = counter++;
            stack.Push(v);
            onStack.Add(v);
            foreach (var w0 in edges(ids[v]))
            {
                if (!ids.TryGetValue(w0, out var wm)) continue;
                string w = wm.Id;
                if (!index.ContainsKey(w))
                {
                    Visit(w);
                    low[v] = Math.Min(low[v], low[w]);
                }
                else if (onStack.Contains(w)) low[v] = Math.Min(low[v], index[w]);
            }
            if (low[v] != index[v]) return;
            var group = new List<string>();
            string x;
            do
            {
                x = stack.Pop();
                onStack.Remove(x);
                group.Add(x);
            } while (!string.Equals(x, v, StringComparison.OrdinalIgnoreCase));
            bool self = edges(ids[v]).Any(d => string.Equals(d, v, StringComparison.OrdinalIgnoreCase));
            if (group.Count > 1 || self)
            {
                group.Reverse();
                result.Add(group);
            }
        }
    }

    /// <summary>
    /// Topological order: required dependencies first (hard), optional dependencies and
    /// loadBefore/loadAfter hints when they do not form a cycle (else a warning); ties by the
    /// player's order, then by id.
    /// </summary>
    static List<ModEntry> Order(List<ModEntry> mods, ModSelection selection, Dictionary<string, ModEntry> all)
    {
        var set = mods.ToDictionary(m => m.Id, StringComparer.OrdinalIgnoreCase);
        var after = mods.ToDictionary(m => m.Id, _ => new HashSet<string>(StringComparer.OrdinalIgnoreCase), StringComparer.OrdinalIgnoreCase); // id -> ids that must load before it
        foreach (var m in mods)
            foreach (var d in m.Info.Dependencies)
                if (set.ContainsKey(d.Id)) after[m.Id].Add(set[d.Id].Id);

        bool Reaches(string from, string to)
        {
            // true when "to" must already load before "from" ... i.e. from depends (transitively) on to
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var todo = new Stack<string>();
            todo.Push(from);
            while (todo.Count > 0)
            {
                var x = todo.Pop();
                if (!seen.Add(x)) continue;
                if (string.Equals(x, to, StringComparison.OrdinalIgnoreCase)) return true;
                foreach (var y in after[x]) todo.Push(y);
            }
            return false;
        }
        void Soft(ModEntry owner, string first, string second, string hint, int line)
        {
            // "first" should load before "second"
            if (!set.ContainsKey(first) || !set.ContainsKey(second) || string.Equals(first, second, StringComparison.OrdinalIgnoreCase)) return;
            first = set[first].Id;
            second = set[second].Id;
            if (after[second].Contains(first)) return;
            if (Reaches(first, second))
            {
                owner.Messages.Add(new ModMessage(ModSeverity.Warning, owner.Id, $"Ladehinweis „{hint}“ wird ignoriert, er widerspricht anderen Abhängigkeiten (Kreis)", owner.ManifestFile, line));
                return;
            }
            after[second].Add(first);
        }
        // Optional dependencies first: they win over plain load hints.
        foreach (var m in mods.OrderBy(m => m.Id, StringComparer.Ordinal))
            foreach (var d in m.Info.OptionalDependencies) Soft(m, d.Id, m.Id, "optionalDependencies: " + d.Id, d.Line);
        foreach (var m in mods.OrderBy(m => m.Id, StringComparer.Ordinal))
        {
            string text = m.Source.ManifestJson;
            foreach (var b in m.Info.LoadBefore) Soft(m, m.Id, b, "loadBefore: " + b, ModManifestInfo.LineOf(text, "loadBefore"));
            foreach (var a in m.Info.LoadAfter) Soft(m, a, m.Id, "loadAfter: " + a, ModManifestInfo.LineOf(text, "loadAfter"));
        }

        // Kahn: always take the ready mod that comes first in the player's order (then by id).
        var result = new List<ModEntry>();
        var remaining = mods.ToList();
        var done = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while (remaining.Count > 0)
        {
            var next = remaining.Where(m => after[m.Id].All(done.Contains))
                .OrderBy(m => selection?.OrderOf(m.Id) ?? int.MaxValue).ThenBy(m => m.Id, StringComparer.Ordinal).FirstOrDefault();
            if (next == null)
            {
                // Cannot happen (hard cycles were removed, soft edges never close one); keep the rest by id.
                result.AddRange(remaining.OrderBy(m => m.Id, StringComparer.Ordinal));
                break;
            }
            result.Add(next);
            done.Add(next.Id);
            remaining.Remove(next);
        }
        return result;
    }
}

/// <summary>Multiplayer: German explanation why the own mods do not fit the server's.</summary>
public static class ModCompat
{
    public const string Prefix = "Mods passen nicht zum Server: ";

    /// <summary>
    /// Null when <paramref name="own"/> (the active mods, in load order) matches <paramref name="server"/>
    /// (id, version, content hash and order). Otherwise one German sentence per mod with the exact mod,
    /// the version the server needs and the version present here; <paramref name="installed"/> (all
    /// installed mods, also switched off ones) tells "nicht installiert" from "deaktiviert".
    /// </summary>
    public static string Explain(IEnumerable<ModRef> server, IEnumerable<ModRef> own, IEnumerable<ModRef> installed = null)
    {
        var s = (server ?? Enumerable.Empty<ModRef>()).Where(m => m != null).ToList();
        var o = (own ?? Enumerable.Empty<ModRef>()).Where(m => m != null).ToList();
        var ownById = o.GroupBy(m => m.Id, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var serverIds = new HashSet<string>(s.Select(m => m.Id), StringComparer.OrdinalIgnoreCase);
        var inst = (installed ?? Enumerable.Empty<ModRef>()).Where(m => m != null).GroupBy(m => m.Id, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var parts = new List<string>();
        foreach (var m in s.OrderBy(m => m.Id, StringComparer.Ordinal))
        {
            string label = $"„{Name(m)}“ ({m.Id})";
            if (ownById.TryGetValue(m.Id, out var mine))
            {
                if (mine.Version != m.Version) parts.Add($"{label}: Server braucht Version {m.Version}, bei dir ist Version {mine.Version} aktiv");
                else if (!string.Equals(mine.Hash, m.Hash, StringComparison.OrdinalIgnoreCase))
                    parts.Add($"{label} {m.Version}: gleiche Version, aber anderer Inhalt (Server [{m.Hash}], du [{mine.Hash}])");
            }
            else if (inst.TryGetValue(m.Id, out var off))
            {
                parts.Add(off.Version == m.Version
                    ? $"{label}: Server braucht Version {m.Version}, bei dir installiert, aber deaktiviert – im Mod-Manager aktivieren"
                    : $"{label}: Server braucht Version {m.Version}, bei dir ist Version {off.Version} installiert (deaktiviert)");
            }
            else parts.Add($"{label}: Server braucht Version {m.Version}, bei dir nicht installiert");
        }
        foreach (var m in o.Where(m => !serverIds.Contains(m.Id)).OrderBy(m => m.Id, StringComparer.Ordinal))
            parts.Add($"„{Name(m)}“ ({m.Id}) {m.Version}: der Server nutzt diese Mod nicht – im Mod-Manager deaktivieren");
        if (parts.Count == 0)
        {
            var so = s.Select(m => m.Id).ToList();
            var oo = o.Select(m => m.Id).ToList();
            if (!so.SequenceEqual(oo, StringComparer.OrdinalIgnoreCase))
                parts.Add($"andere Ladereihenfolge (Server: {string.Join(" → ", so)}; du: {string.Join(" → ", oo)})");
        }
        return parts.Count == 0 ? null : Prefix + string.Join("; ", parts) + ".";
    }

    static string Name(ModRef m) => string.IsNullOrWhiteSpace(m.Name) ? m.Id : m.Name;

    /// <summary>
    /// 0.42 "Mods passend machen und verbinden": the switches that make the own mods fit the server without a download –
    /// active mods the server does not use go off, mods the server needs that are installed here (same version and
    /// content) but switched off go on. Null when that is not enough (missing mod, other version or content, nothing to
    /// switch). The caller checks the result once more with the resolver (dependencies, order).
    /// </summary>
    public static List<ModChoice> FixFor(IEnumerable<ModRef> server, IEnumerable<ModRef> own, IEnumerable<ModRef> installed)
    {
        var s = (server ?? Enumerable.Empty<ModRef>()).Where(m => m != null).ToList();
        var o = (own ?? Enumerable.Empty<ModRef>()).Where(m => m != null).ToList();
        var inst = (installed ?? Enumerable.Empty<ModRef>()).Where(m => m != null).ToList();
        var changes = new List<ModChoice>();
        foreach (var m in s)
        {
            var mine = o.FirstOrDefault(x => string.Equals(x.Id, m.Id, StringComparison.OrdinalIgnoreCase));
            if (mine != null)
            {
                if (mine.Version != m.Version || !string.Equals(mine.Hash, m.Hash, StringComparison.OrdinalIgnoreCase)) return null;
                continue;
            }
            var off = inst.FirstOrDefault(x => string.Equals(x.Id, m.Id, StringComparison.OrdinalIgnoreCase));
            if (off == null || off.Version != m.Version || !string.Equals(off.Hash, m.Hash, StringComparison.OrdinalIgnoreCase)) return null;
            changes.Add(new ModChoice { Id = m.Id, Enabled = true });
        }
        foreach (var m in o.Where(m => !s.Any(x => string.Equals(x.Id, m.Id, StringComparison.OrdinalIgnoreCase))))
            changes.Add(new ModChoice { Id = m.Id, Enabled = false });
        return changes.Count == 0 ? null : changes;
    }

    /// <summary>German list of a fix for the dialog ("„Extra-Mod“ ausschalten").</summary>
    public static string FixText(IEnumerable<ModChoice> fix, IEnumerable<ModRef> known) =>
        string.Join(", ", (fix ?? Enumerable.Empty<ModChoice>()).Select(c =>
        {
            var m = (known ?? Enumerable.Empty<ModRef>()).FirstOrDefault(k => k != null && string.Equals(k.Id, c.Id, StringComparison.OrdinalIgnoreCase));
            return $"„{(m != null ? Name(m) : c.Id)}“ {(c.Enabled ? "einschalten" : "ausschalten")}";
        }));
}
