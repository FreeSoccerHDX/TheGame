using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;

namespace Gnomeworks.Game;

// 0.16 attribute schema and modifier pipeline (roadmap stage 35, concept chapter 11 "Regelvertrag 2.0").
//
// Targets (the hero today; workers and buildings are described for the research sources) expose
// attributes from data/attributes.json. Modifiers come from sources (ModifierSource: researched techs,
// reached ages, socketed runes; later skills and equipment, stages 38-39) and are combined by one
// deterministic pipeline (ModifierPipeline.Evaluate), which also returns every contribution so the
// interface can explain a value (AttributeValue.Explain). Godot-free, used by the authority and clients.

/// <summary>How a modifier changes an attribute (concept 11.1; the step of the contract in brackets).</summary>
public enum ModifierOp : byte
{
    /// <summary>Fixed amount on the base value (+20 / −4) [4].</summary>
    Flat = 0,
    /// <summary>Percent into the shared percent sum (+15 = +15 %) [5].</summary>
    Percent = 1,
    /// <summary>Special multiplier after the percent sum (1.5 = ×1,5) [6].</summary>
    Multiply = 2,
    /// <summary>Replaces the base value; the highest priority wins [2].</summary>
    OverrideBase = 3,
    /// <summary>Added to the final value, the cap still applies [8].</summary>
    Extra = 4,
    /// <summary>Added to the final value after the cap ("ignore_cap") [8].</summary>
    ExtraFree = 5,
    /// <summary>Replaces the final value; the highest priority wins [9].</summary>
    OverrideFinal = 6,
}

/// <summary>Stacking of equal modifiers in one stacking group (concept 11.4).</summary>
public enum StackMode : byte
{
    /// <summary>"unbegrenzt": every instance counts fully.</summary>
    Unlimited = 0,
    /// <summary>"begrenzt(n)": only the n strongest instances count.</summary>
    Limited = 1,
    /// <summary>"abnehmend(d)": the i-th strongest instance counts with d^(i−1).</summary>
    Diminishing = 2,
    /// <summary>"höchster_gewinnt": only the strongest instance counts.</summary>
    Highest = 3,
}

/// <summary>Where a modifier comes from (for the explanation and for later rules).</summary>
public enum SourceKind : byte
{
    Other = 0,
    Research = 1,
    Age = 2,
    Rune = 3,
    /// <summary>Stage 39: an equipped item (Equipment.cs).</summary>
    Equipment = 4,
    /// <summary>Stage 38: a learned skill node (HeroSkills.cs).</summary>
    Skill = 5,
}

/// <summary>One attribute of the schema (data/attributes.json).</summary>
public sealed class AttributeDef
{
    /// <summary>Stable id, e.g. "hero.damage" (saves and data refer to it; never rename).</summary>
    public string Id { get; set; } = "";
    /// <summary>German name ("Schaden").</summary>
    public string Name { get; set; } = "";
    /// <summary>German one-line explanation of what the value does.</summary>
    public string Description { get; set; } = "";
    /// <summary>"hero", "worker" or "building".</summary>
    public string Target { get; set; } = "hero";
    /// <summary>Unit shown after the value ("%", "m/s", "" for plain numbers).</summary>
    public string Unit { get; set; } = "";
    /// <summary>Base value (some attributes take their base from the situation, e.g. the weapon's damage).</summary>
    public double Base { get; set; }
    /// <summary>Lowest regular result (step 7), null = none.</summary>
    public double? Min { get; set; }
    /// <summary>Highest regular result (step 7), null = none.</summary>
    public double? Max { get; set; }
    /// <summary>Whole numbers only (step 10).</summary>
    public bool Integer { get; set; }
    /// <summary>Decimals in the display.</summary>
    public int Decimals { get; set; }
    /// <summary>Research modifier key read as a source (TechStore, e.g. "hero.damage"); null = none.</summary>
    public string TechKey { get; set; }
    /// <summary>How the research value counts: "percent" (default) or "flat".</summary>
    public string TechOp { get; set; } = "percent";
}

/// <summary>One modifier on one attribute.</summary>
public sealed class AttributeModifier
{
    public string Attribute { get; set; } = "";
    /// <summary>"flat", "percent", "multiply", "override_base", "extra", "extra_free", "override_final".</summary>
    public string Op { get; set; } = "percent";
    public double Value { get; set; }
    /// <summary>Overrides: the highest priority wins (equal: the smaller source id).</summary>
    public int Priority { get; set; }

    public ModifierOp Kind => ModifierPipeline.ParseOp(Op) ?? ModifierOp.Percent;
}

/// <summary>Stacking rule of a source (concept 11.4). Default (K15): limited(1) per stacking group.</summary>
public sealed class StackRule
{
    /// <summary>"unlimited", "limited", "diminishing", "highest".</summary>
    public string Mode { get; set; } = "limited";
    /// <summary>limited: how many instances count.</summary>
    public int Count { get; set; } = 1;
    /// <summary>diminishing: factor d of every further instance (0 &lt; d &lt; 1).</summary>
    public double Factor { get; set; } = 0.5;
    /// <summary>Stacking group (null = the source's own group, e.g. the rune id).</summary>
    public string Group { get; set; }

    public StackMode Kind => Mode?.Trim().ToLowerInvariant() switch
    {
        "unlimited" or "unbegrenzt" => StackMode.Unlimited,
        "diminishing" or "abnehmend" => StackMode.Diminishing,
        "highest" or "höchster_gewinnt" => StackMode.Highest,
        _ => StackMode.Limited,
    };

    public static readonly StackRule Unlimited = new() { Mode = "unlimited" };

    /// <summary>German rule text: "gleiche Runen wirken abnehmend: 100 %, 50 %, 25 %".</summary>
    public string Text(string what = "gleiche Runen") => Kind switch
    {
        StackMode.Unlimited => $"{what} wirken alle voll",
        StackMode.Diminishing => $"{what} wirken abnehmend: 100 %, {AttributeFormat.Number(Factor * 100, 0)} %, {AttributeFormat.Number(Factor * Factor * 100, 0)} %",
        StackMode.Highest => "nur die stärkste Rune dieser Gruppe wirkt",
        _ => Count <= 1 ? $"nur eine wirkt, weitere {what} bleiben ohne Wirkung" : $"höchstens {Count} wirken",
    };
}

/// <summary>
/// A named group of modifiers (a researched tech, a socketed rune; later a skill or a piece of equipment).
/// Stage 38/39 add their own sources: build one per skill node or equipped item and pass it to
/// <see cref="ModifierPipeline.Evaluate"/> (the authority collects them through GameAuthority.HeroSourceProviders).
/// </summary>
public sealed class ModifierSource
{
    /// <summary>Stable id (orders equal values and the special multipliers deterministically).</summary>
    public string Id { get; set; } = "";
    public SourceKind Kind { get; set; }
    /// <summary>German name for the explanation ("Rune der Stärke (Platz 1)").</summary>
    public string Name { get; set; } = "";
    public List<AttributeModifier> Modifiers { get; set; } = new();
    /// <summary>Stacking rule; null = unlimited (research, ages).</summary>
    public StackRule Stacking { get; set; }
    /// <summary>Stacking group when <see cref="StackRule.Group"/> is null (e.g. the rune's item id).</summary>
    public string Group { get; set; }
}

/// <summary>What one modifier of one source did to a value.</summary>
public sealed class Contribution
{
    public string SourceId { get; init; } = "";
    public string SourceName { get; init; } = "";
    public SourceKind Kind { get; init; }
    public ModifierOp Op { get; init; }
    /// <summary>The value as the source states it.</summary>
    public double Value { get; init; }
    /// <summary>Share that counts after stacking (1 = full, 0.5 = half, 0 = no effect).</summary>
    public double Weight { get; init; } = 1;
    /// <summary>The value that went into the calculation (Value × Weight; for multipliers 1 + (Value − 1) × Weight).</summary>
    public double Applied { get; init; }
    /// <summary>German note on stacking ("abnehmend 50 %", "wirkt nicht: höchstens 1").</summary>
    public string Note { get; init; } = "";
    public bool Active => Weight > 0;
}

/// <summary>The result of the pipeline for one attribute, with every step for the explanation.</summary>
public sealed class AttributeValue
{
    public AttributeDef Def { get; init; }
    /// <summary>Base value before override-base.</summary>
    public double Base { get; init; }
    /// <summary>Base value after override-base (B').</summary>
    public double BaseUsed { get; init; }
    public double FlatSum { get; init; }
    /// <summary>Sum of the percent modifiers (already limited to ≥ <see cref="ModifierPipeline.PercentFloor"/>).</summary>
    public double PercentSum { get; init; }
    public double Multiplier { get; init; } = 1;
    public double ExtraSum { get; init; }
    public bool Capped { get; init; }
    public bool Overridden { get; init; }
    public double Total { get; init; }
    public List<Contribution> Contributions { get; init; } = new();

    /// <summary>Total / base (1 = unchanged; base 0: 1).</summary>
    public double Factor => Math.Abs(Base) < 1e-12 ? 1 : Total / Base;
    public bool Changed => Math.Abs(Total - Base) > 1e-9;

    /// <summary>German explanation lines: base, every source, the formula and the result.</summary>
    public List<string> Explain()
    {
        var lines = new List<string> { $"Grundwert: {AttributeFormat.Value(Def, Base)}" };
        foreach (var c in Contributions)
        {
            string note = c.Note.Length > 0 ? $" ({c.Note})" : "";
            lines.Add($"{AttributeFormat.Modifier(Def, c.Op, c.Active ? c.Applied : c.Value)} {c.SourceName}{note}");
        }
        if (Contributions.Count == 0) lines.Add("keine Boni");
        else
        {
            string formula = $"({AttributeFormat.Number(BaseUsed, 2)} + {AttributeFormat.Number(FlatSum, 2)}) × (1 + {AttributeFormat.Number(PercentSum, 1)} %)";
            if (Math.Abs(Multiplier - 1) > 1e-9) formula += $" × {AttributeFormat.Number(Multiplier, 2)}";
            if (Math.Abs(ExtraSum) > 1e-9) formula += $" + {AttributeFormat.Number(ExtraSum, 2)}";
            lines.Add("Rechnung: " + formula + (Capped ? " (Grenze erreicht)" : ""));
        }
        lines.Add($"Ergebnis: {AttributeFormat.Value(Def, Total)}");
        return lines;
    }
}

/// <summary>German number formats of attribute values.</summary>
public static class AttributeFormat
{
    static readonly CultureInfo German = global::Gnomeworks.Game.GermanFormat.Culture;

    /// <summary>Number with up to <paramref name="decimals"/> decimals (German comma, no trailing zeros).</summary>
    public static string Number(double v, int decimals)
    {
        if (!double.IsFinite(v)) return "–";
        string fmt = decimals <= 0 ? "0" : "0." + new string('#', decimals);
        return Math.Round(v, Math.Max(0, decimals), MidpointRounding.AwayFromZero).ToString(fmt, German);
    }

    /// <summary>"4,6 m/s", "115 %", "100".</summary>
    public static string Value(AttributeDef def, double v)
    {
        string n = Number(v, def?.Decimals ?? 1);
        string unit = def?.Unit ?? "";
        return unit.Length == 0 ? n : $"{n} {unit}";
    }

    /// <summary>"+15 %", "+10", "×1,5", "Basis = 50".</summary>
    public static string Modifier(AttributeDef def, ModifierOp op, double v)
    {
        string sign = v >= 0 ? "+" : "−";
        double a = Math.Abs(v);
        return op switch
        {
            ModifierOp.Percent => $"{sign}{Number(a, 1)} %",
            ModifierOp.Multiply => $"×{Number(v, 2)}",
            ModifierOp.OverrideBase => $"Basis = {Number(v, 2)}",
            ModifierOp.OverrideFinal => $"Endwert = {Number(v, 2)}",
            _ => $"{sign}{Number(a, Math.Max(1, def?.Decimals ?? 1))}" + (string.IsNullOrEmpty(def?.Unit) || def.Unit == "%" ? "" : " " + def.Unit),
        };
    }
}

/// <summary>All attributes (data/attributes.json).</summary>
public static class AttributeDatabase
{
    static List<AttributeDef> _list = Defaults();
    static Dictionary<string, AttributeDef> _byId = _list.ToDictionary(a => a.Id, StringComparer.Ordinal);

    /// <summary>Built-in hero attributes (same as data/attributes.json) until a file is loaded (rule tests, missing file).</summary>
    public static List<AttributeDef> Defaults() => new()
    {
        new() { Id = "hero.health", Name = "Leben", Base = 100, Min = 10, Max = 1000, Integer = true },
        new() { Id = "hero.armor", Name = "Rüstung", Base = 0, Min = 0, Max = 500, Integer = true },
        new() { Id = "hero.damage", Name = "Schaden", Base = 3, Min = 0.1, Decimals = 1, TechKey = "hero.damage" },
        new() { Id = "hero.attackSpeed", Name = "Angriffstempo", Unit = "%", Base = 100, Min = 25, Max = 300 },
        new() { Id = "hero.moveSpeed", Name = "Laufgeschwindigkeit", Unit = "m/s", Base = 4.2, Min = 1, Max = 8.4, Decimals = 2 },
        new() { Id = "hero.gatherSpeed", Name = "Abbautempo", Unit = "%", Base = 100, Min = 25, Max = 400 },
        new() { Id = "hero.workSpeed", Name = "Arbeitstempo", Unit = "%", Base = 100, Min = 25, Max = 400 }, // 0.16 stage 38
        new() { Id = "hero.workAura", Name = "Anführer-Aura", Unit = "%", Base = 0, Min = 0, Max = 100 },
    };

    /// <summary>Back to the built-in defaults (tests).</summary>
    public static void Reset()
    {
        _list = Defaults();
        _byId = _list.ToDictionary(a => a.Id, StringComparer.Ordinal);
    }

    public static IReadOnlyList<AttributeDef> All => _list;
    public static IReadOnlyList<string> Warnings { get; private set; } = Array.Empty<string>();

    public static AttributeDef Get(string id) => id != null && _byId.TryGetValue(id, out var d) ? d : null;

    /// <summary>Attributes of a target in file order.</summary>
    public static IEnumerable<AttributeDef> For(string target) => _list.Where(a => a.Target == target);

    /// <summary>Reads an attributes.json document ({"attributes": [...]} or an array). Bad entries are skipped.</summary>
    public static void LoadFromJson(string json)
    {
        var warnings = new List<string>();
        var list = new List<AttributeDef>();
        var byId = new Dictionary<string, AttributeDef>(StringComparer.Ordinal);
        foreach (var a in GameJson.ReadList<AttributeDef>(json, "attributes", warnings))
        {
            if (string.IsNullOrWhiteSpace(a.Id))
            {
                warnings.Add("attribute without id skipped");
                continue;
            }
            a.Id = a.Id.Trim();
            if (string.IsNullOrWhiteSpace(a.Name)) a.Name = a.Id;
            a.Target = string.IsNullOrWhiteSpace(a.Target) ? "hero" : a.Target.Trim().ToLowerInvariant();
            a.Unit ??= "";
            a.Description ??= "";
            if (!double.IsFinite(a.Base)) a.Base = 0;
            a.Decimals = Math.Clamp(a.Decimals, 0, 3);
            if (a.TechKey != null && a.TechKey.Trim().Length == 0) a.TechKey = null;
            if (byId.TryGetValue(a.Id, out var old)) list.Remove(old);
            list.Add(a);
            byId[a.Id] = a;
        }
        _list = list;
        _byId = byId;
        Warnings = warnings;
    }
}

/// <summary>
/// The modifier pipeline: the binding order of concept 11.2 ("Regelvertrag", version <see cref="ContractVersion"/>):
/// 1 base, 2 override-base, 3 conditions (none yet), 4 flat sum, 5 percent sum, 6 special multipliers (by source id),
/// 7 caps, 8 extras (capped, then free), 9 override-final, 10 rounding. Stacking (11.4) is resolved before.
/// </summary>
public static class ModifierPipeline
{
    /// <summary>Version of the calculation contract (saved in metadata.json as modifierContractVersion).</summary>
    public const int ContractVersion = 2;
    /// <summary>Lowest percent sum (−90 %: a value never falls below a tenth by percent maluses).</summary>
    public const double PercentFloor = -90;

    public static ModifierOp? ParseOp(string op) => op?.Trim().ToLowerInvariant() switch
    {
        "flat" or "add" or "additiv" => ModifierOp.Flat,
        "percent" or "prozent" => ModifierOp.Percent,
        "multiply" or "mult" => ModifierOp.Multiply,
        "override_base" => ModifierOp.OverrideBase,
        "extra" => ModifierOp.Extra,
        "extra_free" => ModifierOp.ExtraFree,
        "override_final" => ModifierOp.OverrideFinal,
        _ => null,
    };

    sealed record Instance(ModifierSource Source, AttributeModifier Mod, ModifierOp Op, int Index);

    /// <summary>
    /// Evaluates one attribute: <paramref name="baseValue"/> (null = the definition's base) with every modifier of
    /// <paramref name="sources"/> on this attribute. Deterministic for the same input (order of the sources does not matter).
    /// </summary>
    public static AttributeValue Evaluate(AttributeDef def, double? baseValue, IEnumerable<ModifierSource> sources)
    {
        def ??= new AttributeDef();
        double b = baseValue is { } bv && double.IsFinite(bv) ? bv : def.Base;
        var instances = new List<Instance>();
        int index = 0;
        foreach (var s in (sources ?? Enumerable.Empty<ModifierSource>()).Where(s => s != null).OrderBy(s => s.Id, StringComparer.Ordinal))
            foreach (var m in s.Modifiers ?? new List<AttributeModifier>())
            {
                if (m == null || m.Attribute != def.Id || !double.IsFinite(m.Value) || ParseOp(m.Op) is not { } op) continue;
                instances.Add(new Instance(s, m, op, index++));
            }

        // Stacking (11.4): per stacking group, attribute and operation the strongest instance first.
        var weights = new Dictionary<Instance, (double Weight, string Note)>();
        foreach (var group in instances.GroupBy(i => (Group: i.Source.Stacking?.Group ?? i.Source.Group ?? i.Source.Id, i.Op)))
        {
            var rule = group.First().Source.Stacking ?? StackRule.Unlimited;
            var ordered = group.OrderByDescending(i => Strength(i)).ThenBy(i => i.Source.Id, StringComparer.Ordinal).ThenBy(i => i.Index).ToList();
            bool isOverride = group.Key.Op is ModifierOp.OverrideBase or ModifierOp.OverrideFinal;
            for (int n = 0; n < ordered.Count; n++)
            {
                var mode = isOverride && rule.Kind == StackMode.Diminishing ? StackMode.Highest : rule.Kind;
                (double w, string note) = mode switch
                {
                    StackMode.Unlimited => (1.0, ""),
                    StackMode.Highest => n == 0 ? (1.0, ordered.Count > 1 ? "stärkste der Gruppe" : "") : (0.0, "wirkt nicht: nur die stärkste zählt"),
                    StackMode.Diminishing => (Math.Pow(Math.Clamp(rule.Factor, 0, 1), n), n == 0 ? "" : $"abnehmend {AttributeFormat.Number(Math.Pow(Math.Clamp(rule.Factor, 0, 1), n) * 100, 1)} %"),
                    _ => n < Math.Max(1, rule.Count) ? (1.0, "") : (0.0, $"wirkt nicht: höchstens {Math.Max(1, rule.Count)}"),
                };
                weights[ordered[n]] = (w, note);
            }
        }

        // 2 override-base, 4 flat, 5 percent, 6 multipliers, 8 extras, 9 override-final.
        double flat = 0, percent = 0, mult = 1, extra = 0, extraFree = 0;
        Instance baseOverride = null, finalOverride = null;
        var contributions = new List<Contribution>();
        foreach (var i in instances)
        {
            var (w, note) = weights[i];
            double v = i.Mod.Value;
            double applied = i.Op == ModifierOp.Multiply ? 1 + (v - 1) * w : v * w;
            contributions.Add(new Contribution
            {
                SourceId = i.Source.Id, SourceName = i.Source.Name ?? i.Source.Id, Kind = i.Source.Kind, Op = i.Op,
                Value = v, Weight = w, Applied = applied, Note = note,
            });
            if (w <= 0) continue;
            switch (i.Op)
            {
                case ModifierOp.Flat: flat += applied; break;
                case ModifierOp.Percent: percent += applied; break;
                case ModifierOp.Multiply: break; // below, in id order
                case ModifierOp.Extra: extra += applied; break;
                case ModifierOp.ExtraFree: extraFree += applied; break;
                case ModifierOp.OverrideBase: if (Wins(i, baseOverride)) baseOverride = i; break;
                case ModifierOp.OverrideFinal: if (Wins(i, finalOverride)) finalOverride = i; break;
            }
        }
        foreach (var i in instances.Where(i => i.Op == ModifierOp.Multiply && weights[i].Weight > 0)
                     .OrderBy(i => i.Source.Id, StringComparer.Ordinal).ThenBy(i => i.Index))
            mult *= 1 + (i.Mod.Value - 1) * weights[i].Weight;

        double b2 = baseOverride?.Mod.Value ?? b;
        percent = Math.Max(PercentFloor, percent);
        double w1 = b2 + flat;
        double w2 = w1 * (1 + percent / 100.0);
        double w3 = w2 * mult;
        double w4 = Clamp(def, w3);
        bool capped = Math.Abs(w4 - w3) > 1e-12;
        double w5 = Clamp(def, w4 + extra) + extraFree;
        double total = finalOverride?.Mod.Value ?? w5;
        if (def.Integer) total = Math.Round(total, MidpointRounding.AwayFromZero);

        return new AttributeValue
        {
            Def = def, Base = b, BaseUsed = b2, FlatSum = flat, PercentSum = percent, Multiplier = mult, ExtraSum = extra + extraFree,
            Capped = capped, Overridden = finalOverride != null, Total = total,
            Contributions = contributions.OrderBy(c => c.Kind).ThenBy(c => c.SourceId, StringComparer.Ordinal).ToList(),
        };
    }

    static double Clamp(AttributeDef def, double v)
    {
        if (def.Min is { } lo && v < lo) v = lo;
        if (def.Max is { } hi && v > hi) v = hi;
        return v;
    }

    static double Strength(Instance i) => i.Op switch
    {
        ModifierOp.Multiply => Math.Abs(i.Mod.Value - 1),
        ModifierOp.OverrideBase or ModifierOp.OverrideFinal => i.Mod.Priority,
        _ => Math.Abs(i.Mod.Value),
    };

    static bool Wins(Instance i, Instance current) =>
        current == null || i.Mod.Priority > current.Mod.Priority
        || (i.Mod.Priority == current.Mod.Priority && string.CompareOrdinal(i.Source.Id, current.Source.Id) < 0);

    // ---------------------------------------------------------------- research as a source

    /// <summary>
    /// The research of a team as sources of one attribute: one source per researched tech and reached age whose
    /// effects name the attribute's <see cref="AttributeDef.TechKey"/> (same sum as TechStore.Modifier).
    /// </summary>
    public static List<ModifierSource> TechSources(AttributeDef def, TechTeamData team)
    {
        var list = new List<ModifierSource>();
        if (def?.TechKey == null || team == null) return list;
        string op = string.Equals(def.TechOp, "flat", StringComparison.OrdinalIgnoreCase) ? "flat" : "percent";
        foreach (var id in team.Researched.OrderBy(x => x, StringComparer.Ordinal))
        {
            var tech = TechDatabase.Get(id);
            double sum = (tech?.Effects ?? new List<TechEffect>()).Where(e => e.Modifier == def.TechKey).Sum(e => e.Value);
            if (tech != null && Math.Abs(sum) > 1e-12) list.Add(Source(id, SourceKind.Research, $"Forschung: {tech.Name}", def.Id, op, sum));
        }
        int age = TechRules.AgeIndex(team);
        for (int i = 0; i <= age && i < TechDatabase.Ages.Count; i++)
        {
            var a = TechDatabase.Ages[i];
            double sum = a.Effects.Where(e => e.Modifier == def.TechKey).Sum(e => e.Value);
            if (Math.Abs(sum) > 1e-12) list.Add(Source(a.Id, SourceKind.Age, $"Zeitalter: {a.Name}", def.Id, op, sum));
        }
        return list;
    }

    static ModifierSource Source(string id, SourceKind kind, string name, string attribute, string op, double value) => new()
    {
        Id = id, Kind = kind, Name = name, Stacking = StackRule.Unlimited,
        Modifiers = new List<AttributeModifier> { new() { Attribute = attribute, Op = op, Value = value } },
    };
}
