using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.UI;

namespace Gnomeworks;

// 0.49 English version: tour step "lang49", and the search for German left on the screen that runs with every picture of any
// tour started with --lang=en --lang-report=FILE.
public partial class Main
{
    /// <summary>A shown text the dictionary cannot (fully) translate, or one the English version cuts off.</summary>
    sealed record LangGap(string Where, string Missing, string Text);

    /// <summary>
    /// Every visible text below <paramref name="root"/> that would show German words in English (tooltips and placeholders
    /// too), and English texts that no longer fit where the German one did. Texts of players (LangService.Raw) are left out.
    /// </summary>
    static List<LangGap> LangGaps(Node root)
    {
        var list = new List<LangGap>();
        var book = L.Book;
        if (book == null) return list;
        void Look(Node node, string kind, string text)
        {
            if (string.IsNullOrEmpty(text) || !node.CanAutoTranslate()) return;
            if (book.Gaps(text) is { Length: > 0 } gaps) list.Add(new(Place(node) + kind, gaps, text));
        }
        void Walk(Node n)
        {
            if (n is CanvasItem { Visible: false } or Node3D { Visible: false } or Window { Visible: false }) return;
            switch (n)
            {
                case Label l:
                    Look(l, "", l.Text);
                    if (l.CanAutoTranslate() && (l.ClipText || l.TextOverrunBehavior != TextServer.OverrunBehavior.NoTrimming) && l.AutowrapMode == TextServer.AutowrapMode.Off)
                        Fits(l, l.Text, l.GetThemeFont("font"), l.GetThemeFontSize("font_size"), l.Size.X);
                    break;
                case Button b:
                    Look(b, "", b.Text);
                    if (b.CanAutoTranslate() && (b.ClipText || b.TextOverrunBehavior != TextServer.OverrunBehavior.NoTrimming))
                        Fits(b, b.Text, b.GetThemeFont("font"), b.GetThemeFontSize("font_size"), b.Size.X - b.GetThemeStylebox("normal").GetMinimumSize().X);
                    break;
                case RichTextLabel r: Look(r, "", r.Text); break;
                case SpinBox s:
                    string unit = LangService.UnitOf(s);
                    if (unit.Length > 0 && (s.Suffix != (s.HasMeta("lang_unit") ? LangService.UnitText(unit) : book.Show(unit)) || book.Gaps(unit).Length > 0)) list.Add(new(Place(s) + " (Einheit)", s.Suffix, unit));
                    break;
                case LineEdit e: Look(e, " (Platzhalter)", e.PlaceholderText); break;
                case TabContainer t: for (int i = 0; i < t.GetTabCount(); i++) Look(t, " (Reiter)", t.GetTabTitle(i)); break;
                case TabBar t: for (int i = 0; i < t.TabCount; i++) Look(t, " (Reiter)", t.GetTabTitle(i)); break;
                case ItemList t: for (int i = 0; i < t.ItemCount; i++) Look(t, " (Eintrag)", t.GetItemText(i)); break;
                case Label3D l: Look(l, "", l.Text); break;
            }
            if (n is Control c) Look(c, " (Tooltip)", UiTables.Strip(c.TooltipText));
            foreach (var child in n.GetChildren()) Walk(child);
        }
        void Fits(Control c, string german, Font font, int size, float room)
        {
            float Width(string s) => font.GetMultilineStringSize(s, HorizontalAlignment.Left, -1, size).X;
            string english = book.Show(german);
            if (Width(english) > room + 1f && Width(german) <= room + 1f) list.Add(new(Place(c), $"ABGESCHNITTEN: {english}", german));
        }
        Walk(root);
        return list;
    }

    /// <summary>The next ancestor written in C# and the node's name ("OptionsMenu/Reset").</summary>
    static string Place(Node n)
    {
        for (var p = n; p != null; p = p.GetParent())
            if (p.GetType().Namespace?.StartsWith("Gnomeworks") == true) return $"{p.GetType().Name}/{n.Name}";
        return n.Name;
    }

    /// <summary>Called for each picture of a tour: the German on it goes to the report.</summary>
    void ReportGerman49(string picture)
    {
        if (!L.Translated || !_args.Has("lang-report")) return;
        var gaps = LangGaps(GetTree().Root);
        foreach (var g in gaps) LangService.Report($"BILD {picture}\t{g.Where}\t{g.Missing}\t{g.Text}");
        GD.Print($"[lang] {picture}: {gaps.Count} texts with German");
    }

    /// <summary>
    /// Tour step "lang49": the options switch the language at once and back, the text of the controls stays German; then main
    /// menu, new world, options and pause menu in English at two window sizes: pictures, no German left, nothing cut off.
    /// Ends in the language and window size it began with. Prints "[auto] lang49: … ok=…".
    /// </summary>
    async Task TourLang49(string dir)
    {
        var settings = GameSettings.Current;
        string before = L.Code, stored = settings.Language;
        var size0 = GetWindow().Size;
        int scale0 = settings.UiScale;
        bool hud = _hud.Visible, menu = _menu.Visible;
        try
        {
            LangService.Switch("de");
            _hud.Visible = false;
            _menu.Visible = false;
            _options.Open();
            _options.ShowSection(OptionsMenu.SectionGame);
            await Frames(3);
            var tab = _options.TabButton(OptionsMenu.SectionGraphics);
            float german = tab.GetMinimumSize().X;
            Click(_options.LanguageButtons[1].GetGlobalRect().GetCenter());
            await Frames(4);
            bool english = L.Code == "en" && settings.Language == "en" && tab.Atr(tab.Text) == "Graphics & Performance" && tab.Text == "Grafik & Leistung" && !Mathf.IsEqualApprox(tab.GetMinimumSize().X, german);
            Click(_options.LanguageButtons[0].GetGlobalRect().GetCenter());
            await Frames(4);
            bool back = L.Code == "de" && tab.Atr(tab.Text) == "Grafik & Leistung" && Mathf.IsEqualApprox(tab.GetMinimumSize().X, german);
            _options.Close();
            GD.Print($"[auto] lang49: the options switch to English at once {english} and back {back} ok={english && back}");

            LangService.Switch("en");
            foreach (var l in new[] { Layouts38[0], Layouts38[1] })
            {
                await SetLayout38(l);
                var gaps = new List<LangGap>();
                async Task Screen(string name, Control c)
                {
                    await Frames(3);
                    foreach (var g in LangGaps(c)) gaps.Add(g with { Where = $"{name}: {g.Where}" });
                    await Shot(dir, $"lang49_{name}_{l.Name}");
                }
                _menu.Visible = true;
                await Screen("main", _menu);
                _menu.Visible = false;
                _newWorld.Open("Mein Dorf");
                await WaitFor(() => _newWorld.MapBox.PictureReady, 30);
                _newWorld.Advanced = false;
                await Screen("newworld", _newWorld);
                _newWorld.Advanced = true;
                await Screen("newworld_advanced", _newWorld);
                _newWorld.Visible = false;
                _options.Open();
                for (int i = 0; i < 4; i++)
                {
                    _options.ShowSection(i);
                    await Screen("options" + i, _options);
                }
                // The longest name of the key list on two lines: the row grows with it, its keys stay in the middle, the neighbours below it.
                var (row, name, keys) = _options.KeyRow("toggle_character");
                int at = row.GetIndex();
                var next = row.GetParent().GetChildOrNull<Control>(at + 1);
                var above = row.GetParent().GetChildOrNull<Control>(at - 1);
                UiReveal.Rect(next ?? row);
                await Frames(3);
                Rect2 r = row.GetGlobalRect(), n = name.GetGlobalRect();
                bool whole = name.GetVisibleLineCount() == name.GetLineCount() && name.GetMinimumSize().Y <= n.Size.Y + 0.5f && r.Encloses(n);
                bool middle = keys.All(k => Mathf.Abs(k.GetGlobalRect().GetCenter().Y - r.GetCenter().Y) < 1.5f && r.Encloses(k.GetGlobalRect()) && k.Size.Y <= k.GetCombinedMinimumSize().Y + 0.5f);
                bool apart = (next == null || next.GetGlobalRect().Position.Y >= r.End.Y) && (above == null || above.GetGlobalRect().End.Y <= r.Position.Y);
                GD.Print(Inv($"[auto] lang49: key list at {l.Name}: '{name.Atr(name.Text)}' on {name.GetLineCount()} lines, row {r.Size.Y:0} high, name whole {whole}, keys ({keys[0].Size.Y:0} high) in the middle {middle}, no overlap with the rows beside it {apart} ok={whole && middle && apart}"));
                await Shot(dir, $"lang49_keyrow_{l.Name}");
                _options.Close();
                _pause.Visible = true;
                await Screen("pause", _pause);
                _pause.Visible = false;
                foreach (var g in gaps) GD.Print($"[lang49] {g.Where}: {g.Missing} <- {g.Text}");
                GD.Print($"[auto] lang49: menus in English at {l.Name}: {gaps.Count} German or cut texts ok={gaps.Count == 0}");
            }
        }
        finally
        {
            LangService.Switch(before);
            settings.Language = stored;
            settings.UiScale = scale0;
            settings.Save();
            GetWindow().Size = size0;
            UiScale.Refresh();
            _newWorld.Visible = _pause.Visible = _options.Visible = false;
            _menu.Visible = menu;
            _hud.Visible = hud;
        }
    }
}
