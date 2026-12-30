using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.UI;

/// <summary>
/// 0.36 (agent D): cost and effect tables. Costs and bonuses stand one below the other in two columns (name | value),
/// the value green when it is good for the player and red when it is bad – by MEANING (TableRules.ToneOf: "−5 Durst"
/// is green, a missing "Bogen 0/1" is red). Windows show a <see cref="GridContainer"/>; tooltips get the same rows as
/// coloured lines (<see cref="Rich"/>: BBCode that <see cref="TooltipStyler"/> draws in colour).
/// </summary>
public static class UiTables
{
    /// <summary>Colour of a row value.</summary>
    public static Color ColorOf(RowTone tone) => tone switch
    {
        RowTone.Good => UiTheme.Positive,
        RowTone.Bad => CraftingStyle.Missing,
        _ => UiTheme.Text,
    };

    /// <summary>A two-column table of cost rows ("Holz | 20" green, "Bogen | 0/1" red); <paramref name="have"/> null = amounts only.</summary>
    public static GridContainer CostRows(IEnumerable<BuildCost> cost, Func<string, int> have, int fontSize = 12) =>
        Table(TableRules.CostRows(cost, have), fontSize);

    /// <summary>A two-column table of effect rows ("Tragekraft der Arbeiter | 10 → 15").</summary>
    public static GridContainer EffectRows(IEnumerable<TableRow> rows, int fontSize = 12) => Table(rows, fontSize);

    /// <summary>A new table with the rows.</summary>
    public static GridContainer Table(IEnumerable<TableRow> rows, int fontSize = 12, float labelWidth = 0)
    {
        var grid = new GridContainer { Name = "Table", Columns = 2, MouseFilter = Control.MouseFilterEnum.Ignore };
        grid.AddThemeConstantOverride("h_separation", 10);
        grid.AddThemeConstantOverride("v_separation", 0);
        grid.SetMeta("font", fontSize);
        grid.SetMeta("labelWidth", labelWidth);
        Fill(grid, rows);
        return grid;
    }

    /// <summary>Puts new rows into a table made by <see cref="Table"/> (reuses its labels; hidden when empty).</summary>
    public static void Fill(GridContainer grid, IEnumerable<TableRow> rows)
    {
        if (grid == null) return;
        var list = (rows ?? Enumerable.Empty<TableRow>()).ToList();
        int size = grid.HasMeta("font") ? (int)grid.GetMeta("font") : 12;
        float labelWidth = grid.HasMeta("labelWidth") ? (float)grid.GetMeta("labelWidth") : 0f;
        int need = list.Count * 2;
        while (grid.GetChildCount() < need)
        {
            bool value = grid.GetChildCount() % 2 == 1;
            var l = CraftingStyle.Text("", size, value ? UiTheme.Text : UiTheme.TextDim, bold: value);
            if (!value && labelWidth > 0)
            {
                l.CustomMinimumSize = new Vector2(labelWidth, 0);
                l.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            }
            if (value) l.HorizontalAlignment = HorizontalAlignment.Right;
            grid.AddChild(l);
        }
        for (int i = 0; i < grid.GetChildCount(); i++)
        {
            if (grid.GetChild(i) is not Label l) continue;
            int r = i / 2;
            if (r >= list.Count)
            {
                l.Visible = false;
                continue;
            }
            var row = list[r];
            bool value = i % 2 == 1;
            // A label-only row ("Schaltet frei: Mühle") spans as the label with an empty value.
            string text = value ? row.Value ?? "" : row.Label ?? "";
            if (l.Text != text) l.Text = text;
            l.Visible = true;
            if (value) l.AddThemeColorOverride("font_color", ColorOf(row.Tone));
        }
        grid.Visible = list.Count > 0;
        grid.SetMeta("plain", TableRules.Plain(list));
    }

    /// <summary>The rows of a table as plain text ("Holz: 20" lines; tests).</summary>
    public static string PlainOf(GridContainer grid) => grid != null && grid.Visible && grid.HasMeta("plain") ? (string)grid.GetMeta("plain") : "";

    // ---------------------------------------------------------------- tooltips

    /// <summary>
    /// Rows as tooltip lines with coloured values ("Holz: [color=…]20[/color]"). <see cref="TooltipStyler"/> shows text
    /// with such tags in colour; elsewhere use <see cref="Strip"/>.
    /// </summary>
    public static string Rich(IEnumerable<TableRow> rows)
    {
        var sb = new StringBuilder();
        foreach (var r in rows ?? Enumerable.Empty<TableRow>())
        {
            if (sb.Length > 0) sb.Append('\n');
            if (r.Item != null && !string.IsNullOrEmpty(r.Value)) sb.Append("[item=").Append(r.Item).Append(']').Append(Escape(r.Label)).Append(": [/item]"); // 0.52.1: drawn as its icon
            else
            {
                sb.Append(Escape(r.Label));
                if (string.IsNullOrEmpty(r.Value)) continue;
                sb.Append(": ");
            }
            if (r.Tone == RowTone.Neutral) sb.Append(Escape(r.Value));
            else sb.Append("[color=#").Append(ColorOf(r.Tone).ToHtml(false)).Append(']').Append(Escape(r.Value)).Append("[/color]");
        }
        return sb.ToString();
    }

    /// <summary>A whole tooltip line in one colour ("[color=…]Dem Dorf fehlen …[/color]").</summary>
    public static string Colored(string text, RowTone tone) =>
        string.IsNullOrEmpty(text) || tone == RowTone.Neutral ? Escape(text ?? "") : $"[color=#{ColorOf(tone).ToHtml(false)}]{Escape(text)}[/color]";

    /// <summary>True if a tooltip text carries colour tags of <see cref="Rich"/>.</summary>
    public static bool IsRich(string text) => !string.IsNullOrEmpty(text) && (text.Contains("[color=#", StringComparison.Ordinal) || text.Contains("[item=", StringComparison.Ordinal));

    /// <summary>The text without the colour tags (what a plain label would show).</summary>
    public static string Strip(string text)
    {
        if (!IsRich(text)) return text ?? "";
        var sb = new StringBuilder(text.Length);
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '[')
            {
                if (string.CompareOrdinal(text, i, "[color=#", 0, 8) == 0 || string.CompareOrdinal(text, i, "[/color]", 0, 8) == 0
                    || string.CompareOrdinal(text, i, "[item=", 0, 6) == 0 || string.CompareOrdinal(text, i, "[/item]", 0, 7) == 0)
                {
                    int end = text.IndexOf(']', i);
                    if (end > i)
                    {
                        i = end;
                        continue;
                    }
                }
                if (string.CompareOrdinal(text, i, "[lb]", 0, 4) == 0)
                {
                    sb.Append('[');
                    i += 3;
                    continue;
                }
            }
            sb.Append(text[i]);
        }
        return sb.ToString();
    }

    /// <summary>"[" in a rich text must be written as [lb].</summary>
    static string Escape(string s) => (s ?? "").Replace("[", "[lb]");

    /// <summary>
    /// Called by <see cref="TooltipStyler"/> for a built-in tooltip label with rich text: the label keeps the plain text
    /// (so the tooltip gets its size) but draws it invisible; a RichTextLabel on top draws the coloured text.
    /// </summary>
    internal static void MakeRich(Label label, string rich, Font font, int size)
    {
        // 0.52.1: a cost row shows the icon of the material; the plain label keeps room for it with spaces.
        float icon = Mathf.Round(font.GetHeight(size));
        float space = Mathf.Max(1f, font.GetStringSize("    ", HorizontalAlignment.Left, -1, size).X / 4f);
        label.Text = Strip(ItemTag.Replace(rich, m => IconOf(m) == null ? m.Value : new string(' ', Mathf.CeilToInt(icon / space) + 2)));
        var color = label.GetThemeColor("font_color");
        label.AddThemeColorOverride("font_color", Colors.Transparent);
        label.AddThemeColorOverride("font_shadow_color", Colors.Transparent);
        label.AddThemeColorOverride("font_outline_color", Colors.Transparent);
        var rtl = new RichTextLabel
        {
            Name = "Rich",
            BbcodeEnabled = true,
            ScrollActive = false,
            FitContent = false,
            AutowrapMode = TextServer.AutowrapMode.Off,
            ClipContents = false,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        rtl.AddThemeFontOverride("normal_font", font);
        rtl.AddThemeFontSizeOverride("normal_font_size", size);
        rtl.AddThemeColorOverride("default_color", color);
        rtl.AddThemeConstantOverride("line_separation", label.GetThemeConstant("line_spacing"));
        rtl.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        label.AddChild(rtl);
        int at = 0;
        foreach (Match m in ItemTag.Matches(rich))
        {
            var texture = IconOf(m);
            rtl.AppendText(rich[at..m.Index] + (texture == null ? m.Groups[2].Value : ""));
            if (texture != null)
            {
                rtl.AddImage(texture, (int)icon, (int)icon, null, InlineAlignment.Center);
                rtl.AppendText("  ");
            }
            at = m.Index + m.Length;
        }
        rtl.AppendText(rich[at..]);
        LastRich = rich;
    }

    static readonly Regex ItemTag = new(@"\[item=([^\]]+)\](.*?)\[/item\]", RegexOptions.CultureInvariant);

    static Texture2D IconOf(Match tag) => GameData.Icon(tag.Groups[1].Value);

    /// <summary>The last rich tooltip shown (tests).</summary>
    public static string LastRich { get; private set; } = "";
}
