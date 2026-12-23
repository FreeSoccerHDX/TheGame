using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace Gnomeworks.Game;

// 0.16 hero progression (roadmap stages 38-39): experience and levels, skill trees and active abilities from
// data/skills.json, and the progress state of one hero (HeroProgress: experience, learned skill nodes, worn
// equipment; saved per player in entities/heroes.json by HeroStore). Learned nodes and worn items are sources of
// the modifier pipeline (SkillRules.Sources); the authority validates every change (GameAuthority.HeroSkills.cs).
// Godot-free, used by the authority, the client windows and the tests.

/// <summary>The level curve.</summary>
public sealed class SkillLevels
{
    public int MaxLevel { get; set; } = 20;
    /// <summary>Experience from level 1 to level 2.</summary>
    public int FirstLevelXp { get; set; } = 100;
    /// <summary>Every further level needs this factor more experience.</summary>
    public double Growth { get; set; } = 1.25;
    public int PointsPerLevel { get; set; } = 1;
}

/// <summary>Experience the server gives.</summary>
public sealed class SkillXp
{
    public Dictionary<string, int> Kill { get; set; } = new();
    public int KillDefault { get; set; } = 10;
    public int BuildStrike { get; set; } = 1;
    public int BuildFinished { get; set; } = 15;
    public int HeroWork { get; set; } = 3;
    public int Research { get; set; } = 20;
}

/// <summary>One node of a skill tree.</summary>
public sealed class SkillNode
{
    /// <summary>Stable id ("fighter.strength"; saved, never rename).</summary>
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    /// <summary>Row in the tree (0 = top).</summary>
    public int Row { get; set; }
    /// <summary>Skill points.</summary>
    public int Cost { get; set; } = 1;
    public List<string> Requires { get; set; } = new();
    public int MinLevel { get; set; }
    public List<AttributeModifier> Modifiers { get; set; } = new();
    /// <summary>Ability id the node unlocks, or null.</summary>
    public string Ability { get; set; }
    /// <summary>Tree id (set on load).</summary>
    public string Tree { get; set; } = "";
}

/// <summary>A skill tree.</summary>
public sealed class SkillTree
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    /// <summary>"#rrggbb".</summary>
    public string Color { get; set; } = "#c8ccd0";
    public List<SkillNode> Nodes { get; set; } = new();
}

/// <summary>An active hero ability.</summary>
public sealed class AbilityDef
{
    public const string WarCry = "warcry", Whirl = "whirl";

    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    /// <summary>Number of its action: 1 or 2 ("ability_1", "ability_2").</summary>
    public int Key { get; set; } = 1;
    public string Icon { get; set; } = "";
    public double Cooldown { get; set; } = 30;
    public double Duration { get; set; }
    public double Radius { get; set; } = 5;
    public double Value { get; set; }
    /// <summary>0.40: the hero himself deals this many percent more damage while the ability works (Kampfschrei).</summary>
    public double HeroDamage { get; set; }
}

/// <summary>The content of data/skills.json.</summary>
public sealed class SkillData
{
    public SkillLevels Levels { get; set; } = new();
    public SkillXp Xp { get; set; } = new();
    public List<BuildCost> ResetCost { get; set; } = new();
    public List<SkillTree> Trees { get; set; } = new();
    public List<AbilityDef> Abilities { get; set; } = new();
    /// <summary>0.45: aura and orders of the hero (HeroLeader45.cs).</summary>
    public LeaderData Leader { get; set; } = new();
}

/// <summary>All skill trees and abilities (data/skills.json).</summary>
public static class SkillDatabase
{
    static SkillData _data = new();
    static Dictionary<string, SkillNode> _nodes = new(StringComparer.Ordinal);

    public static SkillData Data => _data;
    public static IReadOnlyList<SkillTree> Trees => _data.Trees;
    public static IReadOnlyList<AbilityDef> Abilities => _data.Abilities;
    public static IEnumerable<SkillNode> Nodes => _data.Trees.SelectMany(t => t.Nodes);
    public static IReadOnlyList<string> Warnings { get; private set; } = Array.Empty<string>();

    public static SkillNode Node(string id) => id != null && _nodes.TryGetValue(id, out var n) ? n : null;
    public static AbilityDef Ability(string id) => _data.Abilities.FirstOrDefault(a => a.Id == id);
    public static AbilityDef AbilityOnKey(int key) => _data.Abilities.FirstOrDefault(a => a.Key == key);

    public static void LoadFromJson(string json)
    {
        var warnings = new List<string>();
        var read = JsonSerializer.Deserialize<SkillData>(GameJson.StripBom(json), GameJson.Read) ?? new SkillData();
        read.Levels ??= new SkillLevels();
        read.Levels.MaxLevel = Math.Clamp(read.Levels.MaxLevel, 1, 200);
        read.Levels.FirstLevelXp = Math.Max(1, read.Levels.FirstLevelXp);
        read.Levels.Growth = double.IsFinite(read.Levels.Growth) ? Math.Clamp(read.Levels.Growth, 1, 10) : 1.25;
        read.Levels.PointsPerLevel = Math.Clamp(read.Levels.PointsPerLevel, 0, 10);
        read.Xp ??= new SkillXp();
        read.Xp.Kill ??= new Dictionary<string, int>();
        read.ResetCost = (read.ResetCost ?? new List<BuildCost>()).Where(c => c != null && !string.IsNullOrWhiteSpace(c.Item) && c.Amount > 0).ToList();
        read.Abilities = (read.Abilities ?? new List<AbilityDef>()).Where(a => a != null && !string.IsNullOrWhiteSpace(a.Id)).GroupBy(a => a.Id).Select(g => g.Last()).ToList();
        foreach (var a in read.Abilities)
        {
            if (string.IsNullOrWhiteSpace(a.Name)) a.Name = a.Id;
            a.Description ??= "";
            a.Icon ??= "";
            a.Cooldown = double.IsFinite(a.Cooldown) ? Math.Max(0, a.Cooldown) : 30;
            a.Duration = double.IsFinite(a.Duration) ? Math.Max(0, a.Duration) : 0;
            a.Radius = double.IsFinite(a.Radius) ? Math.Clamp(a.Radius, 0, 100) : 5;
            if (!double.IsFinite(a.Value)) a.Value = 0;
        }
        var nodes = new Dictionary<string, SkillNode>(StringComparer.Ordinal);
        read.Trees = (read.Trees ?? new List<SkillTree>()).Where(t => t != null && !string.IsNullOrWhiteSpace(t.Id)).ToList();
        foreach (var t in read.Trees)
        {
            if (string.IsNullOrWhiteSpace(t.Name)) t.Name = t.Id;
            t.Description ??= "";
            t.Color ??= "#c8ccd0";
            var list = new List<SkillNode>();
            foreach (var n in t.Nodes ?? new List<SkillNode>())
            {
                if (n == null || string.IsNullOrWhiteSpace(n.Id) || nodes.ContainsKey(n.Id.Trim()))
                {
                    warnings.Add($"{t.Id}: skill without id or with a duplicate id skipped");
                    continue;
                }
                n.Id = n.Id.Trim();
                n.Tree = t.Id;
                if (string.IsNullOrWhiteSpace(n.Name)) n.Name = n.Id;
                n.Description ??= "";
                n.Cost = Math.Max(0, n.Cost);
                n.Row = Math.Max(0, n.Row);
                n.Requires = (n.Requires ?? new List<string>()).Where(r => !string.IsNullOrWhiteSpace(r)).Select(r => r.Trim()).ToList();
                n.Modifiers = (n.Modifiers ?? new List<AttributeModifier>()).Where(m => m != null && !string.IsNullOrWhiteSpace(m.Attribute) && double.IsFinite(m.Value)).ToList();
                foreach (var m in n.Modifiers)
                    if (ModifierPipeline.ParseOp(m.Op) == null) warnings.Add($"{n.Id}: unknown op \"{m.Op}\" (percent used)");
                if (string.IsNullOrWhiteSpace(n.Ability)) n.Ability = null;
                else if (!read.Abilities.Any(a => a.Id == n.Ability)) warnings.Add($"{n.Id}: unknown ability \"{n.Ability}\"");
                nodes[n.Id] = n;
                list.Add(n);
            }
            t.Nodes = list;
        }
        foreach (var n in nodes.Values)
            foreach (var r in n.Requires.Where(r => !nodes.ContainsKey(r)).ToList())
            {
                warnings.Add($"{n.Id}: unknown requirement \"{r}\" (ignored)");
                n.Requires.Remove(r);
            }
        read.Leader = LeaderRules.Checked(read.Leader, warnings); // 0.45
        _data = read;
        _nodes = nodes;
        Warnings = warnings;
    }
}

/// <summary>Rules of experience, skills and abilities shared by the authority, the client and the tests.</summary>
public static class SkillRules
{
    public const string TextLearned = "Gelernt";
    public const string TextReset = "Skills zurückgesetzt – alle Skillpunkte sind wieder frei";
    public const string TextUnknown = "Unbekannter Skill";
    public const string TextKnown = "Schon gelernt";
    public const string TextNoPoints = "Nicht genug Skillpunkte";
    public const string TextResetNothing = "Es ist noch kein Skill gelernt";
    public const string TextResetCost = "Für das Zurücksetzen fehlt im Dorflager";
    public const string TextAbilityLocked = "Diese Fähigkeit ist noch nicht freigeschaltet";
    public const string TextAbilityCooldown = "Noch nicht bereit";
    public const string TextAbilityNoEnemy = "Kein Gegner in Reichweite";
    public const string TextAbilitySwimming = "Das geht nicht im Wasser"; // 0.40
    public const string TextAbilityDown = "Das geht nicht, solange du am Boden liegst"; // 0.40

    static SkillLevels L => SkillDatabase.Data.Levels;

    public static int MaxLevel => L.MaxLevel;

    /// <summary>Experience from <paramref name="level"/> to the next level (0 at the maximum).</summary>
    public static int XpForNext(int level) =>
        level < 1 || level >= L.MaxLevel ? 0 : (int)Math.Round(L.FirstLevelXp * Math.Pow(L.Growth, level - 1), MidpointRounding.AwayFromZero);

    /// <summary>Total experience needed to reach <paramref name="level"/> (level 1 = 0).</summary>
    public static int XpToReach(int level)
    {
        int sum = 0;
        for (int l = 1; l < Math.Min(level, L.MaxLevel); l++) sum += XpForNext(l);
        return sum;
    }

    /// <summary>The level of a total experience (1..MaxLevel).</summary>
    public static int LevelOf(int xp)
    {
        int level = 1;
        while (level < L.MaxLevel && xp >= XpToReach(level + 1)) level++;
        return level;
    }

    /// <summary>Skill points earned up to a level.</summary>
    public static int PointsAt(int level) => Math.Max(0, level - 1) * L.PointsPerLevel;

    /// <summary>Points the learned nodes cost.</summary>
    public static int Spent(IEnumerable<string> skills) => (skills ?? Enumerable.Empty<string>()).Sum(id => SkillDatabase.Node(id)?.Cost ?? 0);

    public static int FreePoints(int xp, IEnumerable<string> skills) => PointsAt(LevelOf(xp)) - Spent(skills);

    /// <summary>Why the node cannot be learned now (German), or null.</summary>
    public static string CannotLearn(int xp, IReadOnlyCollection<string> skills, string nodeId)
    {
        var n = SkillDatabase.Node(nodeId);
        skills ??= Array.Empty<string>();
        if (n == null) return TextUnknown;
        if (skills.Contains(n.Id)) return TextKnown;
        if (n.MinLevel > 0 && LevelOf(xp) < n.MinLevel) return $"Benötigt Stufe {n.MinLevel}";
        var missing = n.Requires.Where(r => !skills.Contains(r)).Select(r => SkillDatabase.Node(r)?.Name ?? r).ToList();
        if (missing.Count > 0) return "Benötigt: " + string.Join(", ", missing);
        if (FreePoints(xp, skills) < n.Cost) return TextNoPoints;
        return null;
    }

    /// <summary>One source per learned node ("Skill: Kraftvolle Schläge"); every node counts fully.</summary>
    public static List<ModifierSource> SkillSources(IEnumerable<string> skills)
    {
        var list = new List<ModifierSource>();
        foreach (var id in (skills ?? Enumerable.Empty<string>()).Distinct().OrderBy(x => x, StringComparer.Ordinal))
        {
            var n = SkillDatabase.Node(id);
            if (n == null || n.Modifiers.Count == 0) continue;
            list.Add(new ModifierSource { Id = "skill." + n.Id, Kind = SourceKind.Skill, Name = $"Skill: {n.Name}", Modifiers = n.Modifiers, Stacking = StackRule.Unlimited });
        }
        return list;
    }

    /// <summary>The sources of a hero's progress: learned skills and worn equipment (null = none).</summary>
    public static List<ModifierSource> Sources(HeroProgress progress) =>
        progress == null ? new List<ModifierSource>() : Sources(progress.Skills, progress.Equipment);

    public static List<ModifierSource> Sources(IEnumerable<string> skills, IReadOnlyList<string> equipment)
    {
        var list = SkillSources(skills);
        list.AddRange(EquipmentRules.Sources(equipment));
        return list;
    }

    /// <summary>True if a learned node unlocks the ability.</summary>
    public static bool Unlocked(IEnumerable<string> skills, string ability) =>
        ability != null && (skills ?? Enumerable.Empty<string>()).Any(id => SkillDatabase.Node(id)?.Ability == ability);

    /// <summary>The abilities the learned nodes unlock, by hotkey.</summary>
    public static List<AbilityDef> UnlockedAbilities(IEnumerable<string> skills) =>
        SkillDatabase.Abilities.Where(a => Unlocked(skills, a.Id)).OrderBy(a => a.Key).ToList();

    /// <summary>Experience for slaying an enemy of this kind.</summary>
    public static int KillXp(string kind)
    {
        var xp = SkillDatabase.Data.Xp;
        return kind != null && xp.Kill.TryGetValue(kind, out int v) ? Math.Max(0, v) : Math.Max(0, xp.KillDefault);
    }

    /// <summary>0.49: experience in a cave: a guardian's times the level, a quarter more per level for the others.</summary>
    public static int CaveXp(string kind, int level, bool boss) =>
        boss ? KillXp(kind) * Math.Max(1, level) : (int)Math.Round(KillXp(kind) * (1 + 0.25 * (Math.Max(1, level) - 1)));

    /// <summary>0.42: experience for finishing a line piece (one metre of fence, palisade, wall, path or pier) instead of BuildFinished.</summary>
    public const int LinePieceXp = 1;

    /// <summary>0.42: experience for the blow that finishes a building site: a metre of a line (fence, wall …) gives little.</summary>
    public static int BuildFinishedXp(BuildingDef def) => WayRules.IsLine(def) ? LinePieceXp : Math.Max(0, SkillDatabase.Data.Xp.BuildFinished);

    /// <summary>0.42: experience for a hammer blow; none on a line piece under construction (its finishing blow gives <see cref="LinePieceXp"/>).</summary>
    public static int BuildStrikeXp(BuildingDef def, bool construction) => construction && WayRules.IsLine(def) ? 0 : Math.Max(0, SkillDatabase.Data.Xp.BuildStrike);

    /// <summary>"Schaden +10 %" lines of a list of modifiers.</summary>
    public static List<string> ModifierLines(IEnumerable<AttributeModifier> modifiers)
    {
        var lines = new List<string>();
        foreach (var m in modifiers ?? Enumerable.Empty<AttributeModifier>())
        {
            var a = AttributeDatabase.Get(m.Attribute);
            lines.Add($"{a?.Name ?? m.Attribute} {AttributeFormat.Modifier(a, m.Kind, m.Value)}");
        }
        return lines;
    }

    /// <summary>Effect lines of a node (its modifiers and the ability it unlocks).</summary>
    public static List<string> EffectLines(SkillNode n)
    {
        var lines = ModifierLines(n?.Modifiers);
        if (n?.Ability != null && SkillDatabase.Ability(n.Ability) is { } a) lines.Add($"Fähigkeit {a.Name} (Taste {KeyText.Resolve($"{{key:ability_{a.Key}}}")})");
        return lines;
    }

    /// <summary>"40 Nahrung" (cost of a reset).</summary>
    public static string ResetCostText() => SkillDatabase.Data.ResetCost.Count == 0 ? "kostenlos"
        : string.Join(", ", SkillDatabase.Data.ResetCost.Select(c => $"{c.Amount} {VillageRules.NameOf(c.Item)}"));
}

/// <summary>Progress of one hero as the server sends it (and as it is saved).</summary>
public sealed class HeroProgressData
{
    public int Xp { get; set; }
    public List<string> Skills { get; set; } = new();
    /// <summary>Worn item per equipment slot (null = empty).</summary>
    public List<string> Equipment { get; set; } = new();
    /// <summary>Seconds until an ability is ready again (only abilities on cooldown; not saved).</summary>
    public Dictionary<string, double> Cooldowns { get; set; }
    /// <summary>Seconds an ability still works (Kampfschrei; not saved).</summary>
    public Dictionary<string, double> Active { get; set; }
}

/// <summary>Experience, learned skill nodes and worn equipment of one hero. Raises Changed after every change.</summary>
public sealed class HeroProgress
{
    int _xp;
    readonly List<string> _skills = new();
    string[] _equipment = new string[EquipmentRules.SlotCount];
    Dictionary<string, double> _cooldowns = new(StringComparer.Ordinal);
    Dictionary<string, double> _active = new(StringComparer.Ordinal);

    public event Action Changed;

    public int Xp => _xp;
    public int Level => SkillRules.LevelOf(_xp);
    public int Points => SkillRules.FreePoints(_xp, _skills);
    public IReadOnlyList<string> Skills => _skills;
    public IReadOnlyList<string> Equipment => _equipment;
    /// <summary>Seconds left on the cooldowns as of the last update (client display).</summary>
    public IReadOnlyDictionary<string, double> Cooldowns => _cooldowns;
    /// <summary>Seconds an ability still works as of the last update (client display).</summary>
    public IReadOnlyDictionary<string, double> Active => _active;
    /// <summary>Counts every update (lets displays notice a new cooldown even with equal values).</summary>
    public int Version { get; private set; }
    public bool IsEmpty => _xp == 0 && _skills.Count == 0 && _equipment.All(e => e == null);

    public bool Has(string node) => _skills.Contains(node);
    public string EquippedIn(int slot) => slot >= 0 && slot < _equipment.Length ? _equipment[slot] : null;

    /// <summary>Adds experience; returns the levels gained.</summary>
    public int AddXp(int amount)
    {
        if (amount <= 0) return 0;
        int before = Level;
        _xp = (int)Math.Min(int.MaxValue / 2, (long)_xp + amount);
        Raise();
        return Level - before;
    }

    /// <summary>Adds a node without checks (the authority checks with SkillRules.CannotLearn first).</summary>
    public void Learn(string node)
    {
        if (node == null || _skills.Contains(node)) return;
        _skills.Add(node);
        Raise();
    }

    public void ResetSkills()
    {
        if (_skills.Count == 0) return;
        _skills.Clear();
        Raise();
    }

    public void SetEquipment(int slot, string item)
    {
        if (slot < 0 || slot >= _equipment.Length || _equipment[slot] == item) return;
        _equipment[slot] = item;
        Raise();
    }

    /// <summary>Replaces everything (server data; unknown nodes and items are dropped, slots follow the data).</summary>
    public void Set(HeroProgressData d)
    {
        d ??= new HeroProgressData();
        _xp = Math.Max(0, d.Xp);
        _skills.Clear();
        foreach (var s in d.Skills ?? new List<string>())
            if (SkillDatabase.Node(s) != null && !_skills.Contains(s)) _skills.Add(s);
        var eq = new string[EquipmentRules.SlotCount];
        var list = d.Equipment ?? new List<string>();
        for (int i = 0; i < eq.Length && i < list.Count; i++) eq[i] = EquipmentRules.SlotOf(list[i]) == i ? list[i] : null;
        _equipment = eq;
        _cooldowns = new Dictionary<string, double>(d.Cooldowns ?? new Dictionary<string, double>(), StringComparer.Ordinal);
        _active = new Dictionary<string, double>(d.Active ?? new Dictionary<string, double>(), StringComparer.Ordinal);
        Raise();
    }

    public HeroProgressData ToData(Dictionary<string, double> cooldowns = null, Dictionary<string, double> active = null) => new()
    {
        Xp = _xp, Skills = _skills.ToList(), Equipment = _equipment.ToList(),
        Cooldowns = cooldowns is { Count: > 0 } ? cooldowns : null, Active = active is { Count: > 0 } ? active : null,
    };

    void Raise()
    {
        Version++;
        Changed?.Invoke();
    }
}
