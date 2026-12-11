using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace ModularSandbox.Game;

// 0.16 runes (roadmap stage 36): rune items (data/items.json, category "rune") with their modifiers,
// rarity and stacking rule (data/runes.json); the hero's rune slots (HeroRunes, saved per player in
// entities/heroes.json by HeroStore) and the hero's attributes through the modifier pipeline (HeroStats).
// The authority validates socketing (GameAuthority.Runes.cs); clients only mirror the slots.

/// <summary>A rarity of runes ("common" = Gewöhnlich …).</summary>
public sealed class RuneRarity
{
    public string Id { get; set; } = "common";
    public string Name { get; set; } = "Gewöhnlich";
    /// <summary>Display colour "#rrggbb".</summary>
    public string Color { get; set; } = "#c8ccd0";
    /// <summary>Weight of this rarity in a loot roll per tier (index 0 = tier 1). Missing tiers use the last entry.</summary>
    public List<double> Weights { get; set; } = new() { 1 };
}

/// <summary>One rune: the item id and what it does.</summary>
public sealed class RuneDef
{
    /// <summary>Item id in data/items.json (name, description, icon live there).</summary>
    public string Item { get; set; } = "";
    public string Rarity { get; set; } = "common";
    /// <summary>Lowest loot tier that can roll it (1 = wolves and bandits, 2+ = caves and bosses later).</summary>
    public int Tier { get; set; } = 1;
    /// <summary>Stacking with other runes of its group (default K15: limited(1)).</summary>
    public StackRule Stacking { get; set; } = new();
    public List<AttributeModifier> Modifiers { get; set; } = new();
}

/// <summary>Drop chance of a rune from an enemy kind.</summary>
public sealed class RuneDrop
{
    public double Chance { get; set; }
    public int Tier { get; set; } = 1;
}

/// <summary>The content of data/runes.json.</summary>
public sealed class RuneData
{
    public int Slots { get; set; } = 3;
    public List<RuneRarity> Rarities { get; set; } = new();
    public Dictionary<string, RuneDrop> Drops { get; set; } = new();
    public List<RuneDef> Runes { get; set; } = new();
}

/// <summary>All runes (data/runes.json).</summary>
public static class RuneDatabase
{
    static RuneData _data = new();
    static Dictionary<string, RuneDef> _byItem = new(StringComparer.Ordinal);

    public static RuneData Data => _data;
    public static IReadOnlyList<RuneDef> All => _data.Runes;
    public static IReadOnlyList<string> Warnings { get; private set; } = Array.Empty<string>();

    public static RuneDef Get(string item) => item != null && _byItem.TryGetValue(item, out var r) ? r : null;

    public static RuneRarity Rarity(string id) => _data.Rarities.FirstOrDefault(r => r.Id == id) ?? new RuneRarity { Id = id ?? "common" };

    public static void LoadFromJson(string json)
    {
        var warnings = new List<string>();
        var read = JsonSerializer.Deserialize<RuneData>(GameJson.StripBom(json), GameJson.Read) ?? new RuneData();
        read.Slots = Math.Clamp(read.Slots, 1, 8);
        read.Rarities = (read.Rarities ?? new List<RuneRarity>()).Where(r => r != null && !string.IsNullOrWhiteSpace(r.Id)).ToList();
        foreach (var r in read.Rarities) r.Weights = r.Weights is { Count: > 0 } ? r.Weights.Select(w => double.IsFinite(w) ? Math.Max(0, w) : 0).ToList() : new List<double> { 1 };
        read.Drops = (read.Drops ?? new Dictionary<string, RuneDrop>()).Where(kv => kv.Value != null)
            .ToDictionary(kv => kv.Key, kv => new RuneDrop { Chance = Math.Clamp(double.IsFinite(kv.Value.Chance) ? kv.Value.Chance : 0, 0, 1), Tier = Math.Max(1, kv.Value.Tier) });
        var byItem = new Dictionary<string, RuneDef>(StringComparer.Ordinal);
        var list = new List<RuneDef>();
        foreach (var r in read.Runes ?? new List<RuneDef>())
        {
            if (r == null || string.IsNullOrWhiteSpace(r.Item))
            {
                warnings.Add("rune without item skipped");
                continue;
            }
            r.Item = r.Item.Trim();
            r.Tier = Math.Max(1, r.Tier);
            r.Stacking ??= new StackRule();
            r.Modifiers = (r.Modifiers ?? new List<AttributeModifier>()).Where(m => m != null && !string.IsNullOrWhiteSpace(m.Attribute) && double.IsFinite(m.Value)).ToList();
            foreach (var m in r.Modifiers)
                if (ModifierPipeline.ParseOp(m.Op) == null) warnings.Add($"{r.Item}: unknown op \"{m.Op}\" (percent used)");
            if (byItem.TryGetValue(r.Item, out var old)) list.Remove(old);
            byItem[r.Item] = r;
            list.Add(r);
        }
        read.Runes = list;
        _data = read;
        _byItem = byItem;
        Warnings = warnings;
    }
}

/// <summary>Rules of runes shared by the authority, the client windows and the tests.</summary>
public static class RuneRules
{
    public const string TextSocketed = "Rune eingesetzt";
    public const string TextRemoved = "Rune herausgenommen";
    public const string TextNoFreeSlot = "Alle Runenplätze sind belegt";
    public const string TextNotARune = "Das ist keine Rune";
    public const string TextInventoryFull = "Inventar voll – die Rune bleibt eingesetzt";

    /// <summary>Rune slots of a hero (data/runes.json "slots", default 3).</summary>
    public static int SlotCount => RuneDatabase.Data.Slots;

    public static bool IsRune(string item) => RuneDatabase.Get(item) != null;

    /// <summary>
    /// A rune for a loot roll of <paramref name="tier"/> (1 = wolves and bandits; caves and bosses call it with 2+):
    /// first the rarity by the tier's weights, then an equal choice among the runes of that rarity with Tier ≤ tier.
    /// Null if no rune fits. Deterministic for the same rng state.
    /// </summary>
    public static string RollLoot(Random rng, int tier)
    {
        rng ??= new Random();
        tier = Math.Max(1, tier);
        var pool = RuneDatabase.All.Where(r => r.Tier <= tier).ToList();
        if (pool.Count == 0) return null;
        var rarities = pool.Select(r => r.Rarity).Distinct().OrderBy(x => x, StringComparer.Ordinal)
            .Select(id => (Id: id, Weight: WeightOf(RuneDatabase.Rarity(id), tier))).Where(x => x.Weight > 0).ToList();
        string rarity = rarities.Count == 0 ? pool[0].Rarity : rarities[^1].Id;
        double total = rarities.Sum(x => x.Weight), roll = rng.NextDouble() * total;
        foreach (var (id, w) in rarities)
        {
            if (roll < w)
            {
                rarity = id;
                break;
            }
            roll -= w;
        }
        var choice = pool.Where(r => r.Rarity == rarity).OrderBy(r => r.Item, StringComparer.Ordinal).ToList();
        return choice[rng.Next(choice.Count)].Item;
    }

    static double WeightOf(RuneRarity r, int tier) => r.Weights.Count == 0 ? 0 : r.Weights[Math.Min(tier, r.Weights.Count) - 1];

    /// <summary>A rune dropped by a killed enemy of this kind (chance from data/runes.json "drops"), or null.</summary>
    public static string RollDrop(string enemyKind, Random rng, double chanceScale = 1)
    {
        if (enemyKind == null || !RuneDatabase.Data.Drops.TryGetValue(enemyKind, out var d) || rng == null) return null;
        return rng.NextDouble() < d.Chance * Math.Max(0, chanceScale) ? RollLoot(rng, d.Tier) : null;
    }

    /// <summary>The sources of socketed runes: one per filled slot ("Rune der Stärke (Platz 2)"), stacking group = the rune's group or item.</summary>
    public static List<ModifierSource> Sources(IReadOnlyList<string> slots)
    {
        var list = new List<ModifierSource>();
        if (slots == null) return list;
        for (int i = 0; i < slots.Count; i++)
        {
            var def = RuneDatabase.Get(slots[i]);
            if (def == null) continue;
            list.Add(new ModifierSource
            {
                Id = $"rune.{i + 1}", Kind = SourceKind.Rune, Name = $"{ItemDatabase.NameOf(def.Item)} (Platz {i + 1})",
                Modifiers = def.Modifiers, Stacking = def.Stacking, Group = def.Item,
            });
        }
        return list;
    }

    /// <summary>"Schaden +15 %" lines of a rune.</summary>
    public static List<string> EffectLines(string item)
    {
        var def = RuneDatabase.Get(item);
        var lines = new List<string>();
        if (def == null) return lines;
        foreach (var m in def.Modifiers)
        {
            var a = AttributeDatabase.Get(m.Attribute);
            lines.Add($"{a?.Name ?? m.Attribute} {AttributeFormat.Modifier(a, m.Kind, m.Value)}");
        }
        return lines;
    }

    /// <summary>Tooltip text of a rune: rarity, effects and the stacking rule (German).</summary>
    public static string TooltipText(string item)
    {
        var def = RuneDatabase.Get(item);
        if (def == null) return "";
        var sb = new StringBuilder();
        sb.Append(RuneDatabase.Rarity(def.Rarity).Name).Append(" · Runenplatz des Helden");
        foreach (var l in EffectLines(item)) sb.Append('\n').Append("Wirkung: ").Append(l);
        sb.Append('\n').Append("Stapelung: ").Append(def.Stacking.Text());
        return sb.ToString();
    }
}

/// <summary>The rune slots of one hero (null = empty slot). Raises Changed after every change.</summary>
public sealed class HeroRunes
{
    string[] _slots = new string[RuneRules.SlotCount];

    public event Action Changed;

    public IReadOnlyList<string> Slots => _slots;
    public int Count => _slots.Length;
    public string this[int i] => i >= 0 && i < _slots.Length ? _slots[i] : null;
    public int FirstFree() => Array.FindIndex(_slots, s => s == null);
    public int Filled => _slots.Count(s => s != null);

    /// <summary>Replaces all slots (unknown items are dropped, the count follows RuneRules.SlotCount).</summary>
    public void Set(IEnumerable<string> slots)
    {
        var next = new string[RuneRules.SlotCount];
        int i = 0;
        foreach (var s in slots ?? Enumerable.Empty<string>())
        {
            if (i >= next.Length) break;
            next[i++] = RuneRules.IsRune(s) ? s : null;
        }
        if (next.SequenceEqual(_slots)) return;
        _slots = next;
        Changed?.Invoke();
    }

    public void SetSlot(int i, string item)
    {
        if (i < 0 || i >= _slots.Length) return;
        var next = (string[])_slots.Clone();
        next[i] = item;
        Set(next);
    }

    public List<string> ToList() => _slots.ToList();
}

/// <summary>Saved state of one hero (entities/heroes.json). Stage 38/39 add experience, skills and equipment here.</summary>
public sealed class HeroData
{
    public string PlayerId { get; set; } = "";
    public List<string> Runes { get; set; } = new();
    /// <summary>0.16 stage 38: experience (0 in older files).</summary>
    public int Xp { get; set; }
    /// <summary>0.16 stage 38: learned skill nodes (null in older files).</summary>
    public List<string> Skills { get; set; }
    /// <summary>0.16 stage 39: worn item per equipment slot (null in older files).</summary>
    public List<string> Equipment { get; set; }
}

/// <summary>The heroes of a world by player id (authority side). File entities/heroes.json.</summary>
public sealed class HeroStore
{
    public const string FileName = "heroes.json";
    readonly Dictionary<string, HeroRunes> _runes = new(StringComparer.Ordinal);
    readonly Dictionary<string, HeroProgress> _progress = new(StringComparer.Ordinal); // 0.16 stages 38-39

    public string LastError { get; private set; }
    public bool FromFile { get; private set; }
    /// <summary>
    /// 0.36: the highest worker intelligence level the loaded heroes had learned as "Führung" skills (0 = none). Those skills
    /// are gone (their points come back by themselves); the authority makes the levels village research once and clears this.
    /// </summary>
    public int LegacyWorkerLevel { get; set; }
    public IEnumerable<string> Players => _runes.Keys.Union(_progress.Keys).Distinct();
    /// <summary>0.17: the progress of every hero of the world (worker intelligence of the team, GameAuthority.Intelligence.cs).</summary>
    public IEnumerable<HeroProgress> AllProgress => _progress.Values;

    /// <summary>The rune slots of a player (created on first use).</summary>
    public HeroRunes RunesOf(string playerId)
    {
        playerId ??= "";
        if (!_runes.TryGetValue(playerId, out var r)) _runes[playerId] = r = new HeroRunes();
        return r;
    }

    /// <summary>Experience, skills and equipment of a player (created on first use; 0.16 stages 38-39).</summary>
    public HeroProgress ProgressOf(string playerId)
    {
        playerId ??= "";
        if (!_progress.TryGetValue(playerId, out var p)) _progress[playerId] = p = new HeroProgress();
        return p;
    }

    public List<HeroData> ToData() => Players
        .Where(id => (_runes.TryGetValue(id, out var r) && r.Filled > 0) || (_progress.TryGetValue(id, out var g) && !g.IsEmpty))
        .OrderBy(id => id, StringComparer.Ordinal)
        .Select(id =>
        {
            var d = new HeroData { PlayerId = id, Runes = _runes.TryGetValue(id, out var r) ? r.ToList() : new List<string>() };
            if (_progress.TryGetValue(id, out var g) && !g.IsEmpty)
            {
                d.Xp = g.Xp;
                d.Skills = g.Skills.ToList();
                d.Equipment = g.Equipment.ToList();
            }
            return d;
        }).ToList();

    public void LoadData(IEnumerable<HeroData> data)
    {
        foreach (var h in data ?? Enumerable.Empty<HeroData>())
        {
            if (h == null || h.PlayerId == null) continue;
            RunesOf(h.PlayerId).Set(h.Runes);
            LegacyWorkerLevel = Math.Max(LegacyWorkerLevel, IntelligenceRules.LegacyLevel(h.Skills)); // 0.36: before Set drops the unknown nodes
            if (h.Xp > 0 || h.Skills is { Count: > 0 } || h.Equipment?.Any(e => e != null) == true)
                ProgressOf(h.PlayerId).Set(new HeroProgressData { Xp = h.Xp, Skills = h.Skills, Equipment = h.Equipment });
        }
    }

    public void Load(string folder)
    {
        LastError = null;
        FromFile = false;
        string path = Path.Combine(folder ?? "", FileName);
        try
        {
            if (!File.Exists(path)) return;
            LoadData(JsonSerializer.Deserialize<List<HeroData>>(GameJson.StripBom(File.ReadAllText(path)), GameJson.Read));
            FromFile = true;
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException or NotSupportedException)
        {
            LastError = $"{FileName} unreadable: {e.Message}";
        }
    }

    public void Save(string folder)
    {
        LastError = null;
        try
        {
            CaptureSave(folder).WriteNow();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            LastError = $"{FileName} not saved: {e.Message}";
        }
    }

    /// <summary>0.20 async save: heroes.json serialised now (main thread), written by the <see cref="SaveWriter"/>.</summary>
    public SaveFile CaptureSave(string folder) =>
        new(Path.Combine(folder, FileName), GameJson.Utf8(JsonSerializer.Serialize(ToData(), GameJson.WriteIndented)));
}

/// <summary>
/// The hero's attributes through the pipeline: base values from data/attributes.json (or the situation, e.g. the
/// weapon's damage), research of the team and socketed runes as sources, plus extra sources (skills/equipment later).
/// The authority and the client's window call the same functions with the same data, so both show the same values.
/// </summary>
public static class HeroStats
{
    public const string Health = "hero.health", Armor = "hero.armor", Damage = "hero.damage", AttackSpeed = "hero.attackSpeed",
        MoveSpeed = "hero.moveSpeed", GatherSpeed = "hero.gatherSpeed",
        WorkSpeed = "hero.workSpeed", WorkAura = "hero.workAura"; // 0.16 stage 38 (HeroSkills.cs)

    /// <summary>All sources of a hero for one attribute.</summary>
    public static List<ModifierSource> Sources(AttributeDef def, TechTeamData tech, IReadOnlyList<string> runes, IEnumerable<ModifierSource> extra = null)
    {
        var list = ModifierPipeline.TechSources(def, tech);
        list.AddRange(RuneRules.Sources(runes));
        if (extra != null) list.AddRange(extra.Where(s => s != null));
        return list;
    }

    /// <summary>One attribute of the hero; an unknown attribute evaluates to <paramref name="baseValue"/> (or 0) unchanged.</summary>
    public static AttributeValue Evaluate(string attribute, TechTeamData tech, IReadOnlyList<string> runes, double? baseValue = null, IEnumerable<ModifierSource> extra = null)
    {
        var def = AttributeDatabase.Get(attribute) ?? new AttributeDef { Id = attribute, Name = attribute, Base = baseValue ?? 0 };
        return ModifierPipeline.Evaluate(def, baseValue, Sources(def, tech, runes, extra));
    }

    /// <summary>Total / base of an attribute (1 = unchanged).</summary>
    public static double Factor(string attribute, TechTeamData tech, IReadOnlyList<string> runes, IEnumerable<ModifierSource> extra = null) =>
        Evaluate(attribute, tech, runes, null, extra).Factor;

    /// <summary>
    /// Damage the hero really takes from <paramref name="amount"/>: "Leben" above the base works as more effective hit points
    /// (amount × base / Leben; the health bar stays 0..100) and "Rüstung" reduces it by 100 / (100 + Rüstung).
    /// </summary>
    public static float DamageTaken(float amount, TechTeamData tech, IReadOnlyList<string> runes, IEnumerable<ModifierSource> extra = null)
    {
        if (!(amount > 0)) return amount;
        var health = Evaluate(Health, tech, runes, null, extra);
        double armor = Math.Max(0, Evaluate(Armor, tech, runes, null, extra).Total);
        double hpFactor = health.Total > 1e-6 ? health.Base / health.Total : 1;
        return (float)(amount * hpFactor * 100.0 / (100.0 + armor));
    }

    /// <summary>Totals of every hero attribute ("hero.damage" uses <paramref name="weaponDamage"/> as base) for logs and sync checks.</summary>
    public static Dictionary<string, double> Totals(TechTeamData tech, IReadOnlyList<string> runes, float weaponDamage, IEnumerable<ModifierSource> extra = null)
    {
        var d = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var a in AttributeDatabase.For("hero"))
            d[a.Id] = Math.Round(Evaluate(a.Id, tech, runes, a.Id == Damage ? weaponDamage : null, extra).Total, 4);
        return d;
    }
}
