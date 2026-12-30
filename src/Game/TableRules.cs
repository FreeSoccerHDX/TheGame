using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Gnomeworks.Game;

// 0.36 (agent D): rows of the cost and effect tables ("Was etwas kostet oder was etwas verbessert … untereinander bzw.
// in einer Art Tabelle, grün/rot"). Godot-free: the rows, their colour by MEANING (a smaller "Durst" is good) and the
// texts; src/UI/UiTables.cs draws them as a two-column grid or as coloured tooltip lines.

/// <summary>Colour meaning of a table row.</summary>
public enum RowTone
{
    Neutral = 0,
    /// <summary>Good for the player (green): enough material, a bonus, less thirst.</summary>
    Good = 1,
    /// <summary>Bad for the player (red): material missing, a malus.</summary>
    Bad = 2,
}

/// <summary>One row: "Holz" | "20" or "Tragekraft der Arbeiter" | "10 → 15".</summary>
public sealed record TableRow(string Label, string Value, RowTone Tone = RowTone.Neutral)
{
    /// <summary>0.52.1: the material of a cost row; tooltips show its icon in place of the name.</summary>
    public string Item { get; init; }
}

/// <summary>Builds the rows of cost and effect tables (0.36).</summary>
public static class TableRules
{
    static readonly CultureInfo German = global::Gnomeworks.Game.GermanFormat.Culture;

    /// <summary>Values where a smaller number is better: "−5 Durst" is good (green), "+10 % Dauer" is bad.</summary>
    static readonly string[] LowerIsBetter = { "durst", "hunger", "kosten", "unterhalt", "dauer", "bauzeit", "verbrauch", "abklingzeit", "verschleiß", "schaden genommen", "erhaltener schaden" };

    /// <summary>True if a smaller value of the named stat is better for the player ("Durst", "Unterhalt" …).</summary>
    public static bool LowerBetter(string label)
    {
        if (string.IsNullOrEmpty(label)) return false;
        string l = label.ToLowerInvariant();
        foreach (var w in LowerIsBetter)
            if (l.Contains(w)) return true;
        return false;
    }

    /// <summary>Good when the stat changes the way the player wants (up for most, down for "Durst" and the like).</summary>
    public static RowTone ToneOf(string label, double delta)
    {
        if (!double.IsFinite(delta) || Math.Abs(delta) < 1e-9) return RowTone.Neutral;
        return (delta > 0) != LowerBetter(label) ? RowTone.Good : RowTone.Bad;
    }

    /// <summary>
    /// Cost rows: enough → "Holz" | "20" (green); missing → "Bogen" | "0/1" (red, what is there / what is needed).
    /// <paramref name="have"/> null = no stock known: the amount only, neutral.
    /// </summary>
    public static List<TableRow> CostRows(IEnumerable<BuildCost> cost, Func<string, int> have)
    {
        var rows = new List<TableRow>();
        foreach (var c in cost ?? Enumerable.Empty<BuildCost>())
        {
            if (c == null || string.IsNullOrEmpty(c.Item) || c.Amount <= 0) continue;
            string name = VillageRules.NameOf(c.Item);
            if (have == null)
            {
                rows.Add(new TableRow(name, c.Amount.ToString(German)) { Item = c.Item });
                continue;
            }
            int n = Math.Max(0, have(c.Item));
            rows.Add(n >= c.Amount
                ? new TableRow(name, c.Amount.ToString(German), RowTone.Good) { Item = c.Item }
                : new TableRow(name, $"{n.ToString(German)}/{c.Amount.ToString(German)}", RowTone.Bad) { Item = c.Item });
        }
        return rows;
    }

    /// <summary>True if every cost row is covered.</summary>
    public static bool AllThere(IEnumerable<TableRow> rows) => rows.All(r => r.Tone != RowTone.Bad);

    /// <summary>An effect: "Sättigung" +12 → "+12" green; "Durst" −4 → "−4" green (less thirst is good).</summary>
    public static TableRow Effect(string label, double delta, string unit = "")
    {
        string v = Signed(delta) + (string.IsNullOrEmpty(unit) ? "" : unit.StartsWith(' ') ? unit : " " + unit);
        return new TableRow(label, v, ToneOf(label, delta));
    }

    /// <summary>A change: "Tragekraft der Arbeiter" | "10 → 15" (green when it gets better).</summary>
    public static TableRow Change(string label, double before, double after, string unit = "", int decimals = 1)
    {
        string fmt = decimals <= 0 ? "0" : "0." + new string('#', decimals);
        string u = string.IsNullOrEmpty(unit) ? "" : unit.StartsWith(' ') ? unit : " " + unit;
        return new TableRow(label, $"{before.ToString(fmt, German)}{u} → {after.ToString(fmt, German)}{u}", ToneOf(label, after - before));
    }

    /// <summary>"+5", "−4", "+0,5" (German comma, real minus sign).</summary>
    public static string Signed(double v) => (v < 0 ? "−" : "+") + Math.Abs(v).ToString("0.##", German);

    /// <summary>
    /// A ready German text as a row: "Arbeiter 1 → 2" → "Arbeiter" | "1 → 2"; "Rüstung +3" → "Rüstung" | "+3";
    /// "+15 % Sammeltempo" → "Sammeltempo" | "+15 %". The tone comes from the numbers and the meaning.
    /// 0.49: only a value at the end of the text is split off. Numbers inside brackets or in the middle of a sentence stay
    /// where they are, so a sentence is never torn into two columns.
    /// </summary>
    public static TableRow FromText(string text)
    {
        text = (text ?? "").Trim();
        if (text.Length == 0) return new TableRow("", "");
        int arrow = OutsideBrackets(text, '→');
        if (arrow > 0)
        {
            int start = FirstNumber(text, 0, arrow);
            if (start < 0) return new TableRow(text, "");
            string label = text[..start].Trim().TrimEnd(':').Trim();
            string value = text[start..].Trim();
            double? a = ParseNumber(text, start), b = ParseNumber(text, arrow + 1);
            var tone = a is { } x && b is { } y ? ToneOf(label, y - x) : RowTone.Neutral;
            return new TableRow(label, value, tone);
        }
        // Leading value ("+15 % Sammeltempo") or trailing value ("Rüstung +3", "Leben +10 %").
        if (text[0] is '+' or '−' or '-' or '×')
        {
            int end = text.IndexOf(' ');
            if (end > 0 && end + 2 < text.Length && text[end + 1] == '%' && text[end + 2] == ' ') end += 2;
            if (end > 0)
            {
                string value = text[..end].Trim(), label = text[end..].Trim();
                return new TableRow(label, value, ToneOf(label, SignOf(value)));
            }
        }
        int at = -1, depth = 0;
        for (int i = 1; i < text.Length; i++)
        {
            if (text[i - 1] == '(') depth++;
            else if (text[i - 1] == ')') depth--;
            if (depth == 0 && text[i - 1] == ' ' && (text[i] is '+' or '−' or '×' || (text[i] == '-' && i + 1 < text.Length && char.IsDigit(text[i + 1]))))
            {
                at = i;
                break;
            }
        }
        if (at > 0 && IsValue(text[at..]))
        {
            string label = text[..at].Trim().TrimEnd(':').Trim(), value = text[at..].Trim();
            return new TableRow(label, value, ToneOf(label, SignOf(value)));
        }
        return new TableRow(text, "");
    }

    /// <summary>0.49: index of a character that is not inside round brackets, -1 = none.</summary>
    static int OutsideBrackets(string s, char c)
    {
        int depth = 0;
        for (int i = 0; i < s.Length; i++)
        {
            if (s[i] == '(') depth++;
            else if (s[i] == ')') depth--;
            else if (s[i] == c && depth == 0) return i;
        }
        return -1;
    }

    /// <summary>0.49: a signed number with at most a short unit ("+3", "+10 %", "−5 m je Stufe"), not the rest of a sentence.</summary>
    static bool IsValue(string s)
    {
        int cut = s.IndexOf('(');
        string head = cut >= 0 ? s[..cut] : s; // a remark in brackets may follow
        return s.Length > 1 && char.IsDigit(s[1]) && !head.Contains(", ") && head.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length <= 4;
    }

    /// <summary>+1 / −1 / 0 from a value text ("+3", "−4 %", "×1,2", "×0,8").</summary>
    static double SignOf(string value)
    {
        if (string.IsNullOrEmpty(value)) return 0;
        if (value[0] == '+') return 1;
        if (value[0] is '−' or '-') return -1;
        if (value[0] == '×' && ParseNumber(value, 1) is { } m) return m - 1;
        return 0;
    }

    static int FirstNumber(string s, int from, int to)
    {
        for (int i = from; i < to && i < s.Length; i++)
        {
            if (char.IsDigit(s[i])) return i > 0 && s[i - 1] is '+' or '−' or '-' ? i - 1 : i;
        }
        return -1;
    }

    /// <summary>The first number at or after <paramref name="from"/> ("1.234,5" German), null if none.</summary>
    static double? ParseNumber(string s, int from)
    {
        int i = from;
        while (i < s.Length && !char.IsDigit(s[i])) i++;
        if (i >= s.Length) return null;
        bool negative = i > 0 && s[i - 1] is '−' or '-';
        var sb = new StringBuilder();
        while (i < s.Length && (char.IsDigit(s[i]) || s[i] == ',' || s[i] == '.'))
        {
            if (s[i] == ',') sb.Append('.');
            else if (s[i] != '.') sb.Append(s[i]);
            i++;
        }
        return double.TryParse(sb.ToString().TrimEnd('.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? (negative ? -v : v) : null;
    }

    /// <summary>Plain lines "Holz: 20" (tests, logs, screen readers).</summary>
    public static string Plain(IEnumerable<TableRow> rows) =>
        string.Join("\n", (rows ?? Enumerable.Empty<TableRow>()).Select(r => string.IsNullOrEmpty(r.Value) ? r.Label : $"{r.Label}: {r.Value}"));

    // ---------------------------------------------------------------- research: real totals (0.36)

    /// <summary>
    /// 0.36: a tech effect as a row with the team's real totals instead of the bonus sum: "Tragekraft der Arbeiter" |
    /// "10 → 15" (the base carry plus all bonuses), "Sammeltempo" | "100 % → 115 %". <paramref name="before"/> and
    /// <paramref name="after"/> are the team's modifier sums before and after the tech.
    /// </summary>
    public static TableRow TechChange(TechEffect e, double before, double after)
    {
        if (e == null) return new TableRow("", "");
        string label = TechLabel(e);
        if (e.Modifier == TechRules.KeyCarry)
            return Change(label, UnitRules.CarryCapacityWith(before), UnitRules.CarryCapacityWith(after), "", 0);
        if (e.Modifier == MilitaryRules.KeyArmour)
            return new TableRow(label, $"{Signed(before)} → {Signed(after)}", ToneOf(label, after - before));
        return Change(label, 100 + before, 100 + after, "%", 1);
    }

    /// <summary>The name part of <see cref="TechRules.EffectText"/> without the value ("Tragekraft der Arbeiter").</summary>
    public static string TechLabel(TechEffect e)
    {
        string full = TechRules.EffectText(e);
        var row = FromText(full);
        return string.IsNullOrEmpty(row.Value) ? full : row.Label;
    }

    /// <summary>Card rows of a tech: its bonuses ("Tragekraft der Arbeiter" | "+5"), then "Schaltet frei: …" and rule lines as label-only rows.</summary>
    public static List<TableRow> TechRows(TechDef tech)
    {
        var rows = new List<TableRow>();
        if (tech == null) return rows;
        foreach (var e in tech.Effects ?? new List<TechEffect>())
        {
            var r = FromText(TechRules.EffectText(e));
            rows.Add(string.IsNullOrEmpty(r.Value) ? r : r with { Tone = ToneOf(r.Label, e.Value) });
        }
        foreach (var line in TechRules.EffectLines(tech).Skip(rows.Count)) rows.Add(new TableRow(line, ""));
        return rows;
    }

    // ---------------------------------------------------------------- items (0.36)

    /// <summary>Effect rows of a food item for the hero: "Sättigung" +12, "Durst" −4 (both green).</summary>
    public static List<TableRow> FoodRows(ItemDef def)
    {
        var rows = new List<TableRow>();
        if (def == null) return rows;
        if (def.Food > 0f) rows.Add(Effect("Sättigung", def.Food));
        if (def.Water > 0f) rows.Add(Effect("Durst", -def.Water));
        rows.AddRange(MealRules.Rows(def)); // 0.40: "Heilung" | "+0,32 Leben/s, 23 s lang"
        return rows;
    }

    /// <summary>Rows from ready effect lines ("Rüstung +3", "Angriffstempo +10 %").</summary>
    public static List<TableRow> FromLines(IEnumerable<string> lines) =>
        (lines ?? Enumerable.Empty<string>()).Where(l => !string.IsNullOrWhiteSpace(l)).Select(FromText).ToList();

    /// <summary>Upgrade rows of the next level ("Arbeiter" | "1 → 2", "Lagerplätze" | "4 → 6"); empty at the top level.</summary>
    public static List<TableRow> UpgradeRows(Building b, BuildingDef def) =>
        FromLines((UpgradeRules.EffectText(b, def) ?? "").Split(" · ", StringSplitOptions.RemoveEmptyEntries));
}
